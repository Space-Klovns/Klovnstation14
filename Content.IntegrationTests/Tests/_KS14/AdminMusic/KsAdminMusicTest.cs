using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.AdminMusic;
using Content.Client._KS14.AdminMusic.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests._KS14.Extraction;
using Content.Shared._KS14.AdminMusic;
using Robust.Client;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Console;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using ServerAdminMusicManager = Content.Server._KS14.AdminMusic.KsAdminMusicManager;

namespace Content.IntegrationTests.Tests._KS14.AdminMusic;

/// <summary>
///     The client's admin music: its volume, its popups and when it stops. Headless, so the audio source is a stand-in
///         which only stores what it is told: these check what the manager asks of it, not what is heard.
/// </summary>
[TestOf(typeof(KsAdminMusicManager))]
public sealed class KsAdminMusicTest : GameTest
{
    // Destructive: the manager is a client singleton, and one test disconnects.
    public override PoolSettings PoolSettings => new() { Connected = true, Destructive = true };

    // Minutes long, so the progress bar has room.
    private const string Track = "/Audio/Lobby/monument.ogg";

    private KsAdminMusicManager Manager => Client.ResolveDependency<KsAdminMusicManager>();

    private KsAdminMusicEntry NewEntry(float volume)
    {
        var startTime = Client.ResolveDependency<IGameTiming>().ServerTime - TimeSpan.FromSeconds(10);
        return new KsAdminMusicEntry(new ResPath(Track), volume, startTime);
    }

    private void Receive(params KsAdminMusicEntry[] entries)
        => Manager.OnDataUpdate(new KsAdminMusicDataMessage { EntryCount = (byte)entries.Length, Entries = entries });

    private Control NewContainer()
    {
        var container = new BoxContainer();
        Client.ResolveDependency<IUserInterfaceManager>().RootControl.AddChild(container);
        return container;
    }

    private static KsAdminMusicPopup PopupIn(Control container)
        => container.Children.OfType<KsAdminMusicPopup>().Single();

    private static T Named<T>(KsAdminMusicPopup popup, string name) where T : Control
        => popup.FindControl<T>(name);

    [Test]
    public async Task AVolumeThatIsNoNumberIsRefused()
    {
        // A shell of its own: the pair's fails the test on any error the command writes.
        var shell = new KsRaidAdminCommandsTest.RecordingShell(Server.ResolveDependency<IConsoleHost>(), null);
        string[] args = [Track, "NaN"];
        await Server.WaitPost(() => shell.ConsoleHost.AvailableCommands["playadminmusic"].Execute(shell, string.Empty, args));

        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(shell.Lines.Any(line => line.Error), "the command should say why");
            Assert.That(Server.ResolveDependency<ServerAdminMusicManager>().ActiveEntries, Is.Empty);
        }));
    }

    [Test]
    public async Task VolumeIsGainAndSurvivesMutingAndANewScreen()
    {
        await Client.WaitAssertion(() =>
        {
            var manager = Manager;
            var entry = NewEntry(0.1f);
            var first = NewContainer();
            manager.SetPopupContainer(first);
            Receive(entry);

            var source = manager.ActiveEntryData[entry].AudioSource!;
            Assert.That(source.Gain, Is.EqualTo(0.1f), "the command's fraction is a gain");

            manager.Muted = true;
            Assert.That(source.Gain, Is.Zero);
            manager.Muted = false;
            Assert.That(source.Gain, Is.EqualTo(0.1f), "unmuting restores the track's volume");

            manager.Muted = true;
            Named<Slider>(PopupIn(first), "VolumeSlider").Value = 0.5f;
            Assert.That(source.Gain, Is.Zero, "the slider doesn't break a mute");
            manager.Muted = false;
            Assert.That(source.Gain, Is.EqualTo(0.5f), "nor does a mute lose the slider");

            // Leaving the game screen and coming back builds the popup again.
            manager.TryClearPopupContainer();
            var second = NewContainer();
            manager.SetPopupContainer(second);
            manager.TryPopulatePopupContainer();

            Assert.That(Named<Slider>(PopupIn(second), "VolumeSlider").Value, Is.EqualTo(0.5f));
            Assert.That(source.Gain, Is.EqualTo(0.5f));

            Receive();
        });
    }

    [Test]
    public async Task ATrackStartedOffTheGameScreenGetsAPopupOnTheNextOne()
    {
        await Client.WaitAssertion(() =>
        {
            var manager = Manager;
            var first = NewContainer();
            manager.SetPopupContainer(first);
            manager.TryClearPopupContainer();

            Receive(NewEntry(1f));

            var second = NewContainer();
            manager.SetPopupContainer(second);
            manager.TryPopulatePopupContainer();

            Assert.That(first.Children, Is.Empty);
            Assert.That(second.Children.OfType<KsAdminMusicPopup>().Count(), Is.EqualTo(1));

            Receive();
        });
    }

    [Test]
    public async Task AStoppedTrackIsForgottenOnceTheServerDropsIt()
    {
        await Client.WaitAssertion(() =>
        {
            var manager = Manager;
            var entry = NewEntry(1f);
            var container = NewContainer();
            manager.SetPopupContainer(container);
            Receive(entry);

            var button = Named<Button>(PopupIn(container), "StopMusicButton");
            var onPressed = typeof(BaseButton).GetField("OnPressed", BindingFlags.Instance | BindingFlags.NonPublic)!;
            ((Action<BaseButton.ButtonEventArgs>)onPressed.GetValue(button)!)(null!);

            Receive(entry);
            Assert.That(manager.ActiveEntryData, Is.Empty, "a stopped track doesn't start again");

            Receive();
            Assert.That(manager.EndedEntryCount, Is.Zero);
        });
    }

    [Test]
    public async Task TheProgressBarFollowsServerTime()
    {
        KsAdminMusicEntry entry = null!;
        Control container = null!;
        await Client.WaitPost(() =>
        {
            entry = NewEntry(1f);
            container = NewContainer();
            Manager.SetPopupContainer(container);
            Receive(entry);
        });

        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var timing = Client.ResolveDependency<IGameTiming>();
            var elapsed = (float)(timing.ServerTime - entry.StartTime).TotalSeconds;

            // Real time passes between the frame and this read.
            Assert.That(Named<ProgressBar>(PopupIn(container), "TimeLeftBar").Value, Is.EqualTo(elapsed).Within(2f));

            Receive();
        });
    }

    [Test]
    public async Task DisconnectingStopsEveryTrack()
    {
        await Client.WaitPost(() => Receive(NewEntry(1f)));
        await Client.WaitAssertion(() => Assert.That(Manager.ActiveEntryData, Has.Count.EqualTo(1)));

        await Client.WaitPost(() => Client.ResolveDependency<IBaseClient>().DisconnectFromServer("test"));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() => Assert.That(Manager.ActiveEntryData, Is.Empty));
    }

    [Test]
    public async Task JoiningDuringATrackPlaysItFromWhereItIs()
    {
        var clientNetManager = Client.ResolveDependency<IClientNetManager>();
        var userName = ServerSession!.Name;

        await Client.WaitPost(() => Client.ResolveDependency<IBaseClient>().DisconnectFromServer("test"));
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() =>
        {
            var startTime = Server.ResolveDependency<IGameTiming>().RealTime - TimeSpan.FromSeconds(20);
            Server.ResolveDependency<ServerAdminMusicManager>().AddEntry(new KsAdminMusicEntry(new ResPath(Track), 0.5f, startTime));
        });

        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => clientNetManager.ClientConnect(null!, 0, userName));
        await Pair.RunTicksSync(30);

        await Client.WaitAssertion(() =>
        {
            Assert.That(Manager.ActiveEntryData, Has.Count.EqualTo(1), "somebody joining should hear the track that is playing");
            var source = Manager.ActiveEntryData.Values.Single().AudioSource!;
            Assert.That(source.Gain, Is.EqualTo(0.5f));
            Assert.That(source.PlaybackPosition, Is.EqualTo(20f).Within(10f), "it should be played from where it is by now");
        });
    }
}
