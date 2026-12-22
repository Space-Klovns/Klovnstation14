#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Minigames;
using Content.Client._KS14.Minigames.UI;
using Content.Client._KS14.Tgui.Controls;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>
///     The lobby view follows the server's state in place: a state sent because someone else did something must not close a
///         dropdown the viewer has open, nor rebuild the rows under them.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMinigamePlayersSection))]
public sealed class KsMinigameLobbyUpdateTest : KsMinigameTestBase
{
    private static IEnumerable<T> Descendants<T>(Control root) where T : Control
    {
        foreach (var child in root.Children)
        {
            if (child is T match)
                yield return match;

            foreach (var inner in Descendants<T>(child))
                yield return inner;
        }
    }

    /// <summary>The viewer hosting a lobby with one dummy in it, and the viewer's minigames window open on it.</summary>
    private async Task<(KsMinigamesWindow Window, ICommonSession Other)> HostWithOther()
    {
        var sessions = await GhostSessions(2);
        // The round spawns each dummy into a body a few ticks after it connects; settle them and make them ghosts again.
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);

            var lobby = CreateLobby(sessions[0]);
            Assert.That(Lobbies.Join(sessions[1], lobby.Comp.Id), Is.Null);
        });

        await Client.WaitPost(() => Client.System<KsMinigamesSystem>().RequestOpen());
        await Pair.RunTicksSync(10);

        var window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsMinigamesWindow>().FirstOrDefault();
        Assert.That(window, Is.Not.Null, "the open request should have opened the window");
        Assert.That(window!.ShowingLobby, Is.True);
        return (window, sessions[1]);
    }

    /// <summary>Clicks a dropdown open as a player would.</summary>
    private async Task Open(OptionButton button)
    {
        foreach (var keyState in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var position = button.PixelSize / 2;
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, keyState,
                new ScreenCoordinates(button.GlobalPixelPosition + position, default), true,
                position / button.UIScale, position);
            await Client.DoGuiEvent(button, args);
        }

        await Pair.RunTicksSync(1);
        await Client.WaitPost(() => Assert.That(button.OptionsScroll.IsInsideTree, Is.True, "the click never opened the dropdown"));
    }

    /// <summary>Has the other member pick another kit, which sends everyone in the lobby a new state.</summary>
    private async Task OtherPicksAKit(ICommonSession other)
    {
        await Server.WaitPost(() => Assert.That(Lobbies.SetChoice(other, KsTestMinigameSystem.KitOption, "k2"), Is.Null));
        await Pair.RunTicksSync(10);
    }

    [Test]
    public async Task AnOpenChoiceDropdownStaysOpenWhenSomeoneElsePicks()
    {
        var (window, other) = await HostWithOther();

        OptionButton? button = null;
        KsTguiTableRow? otherRow = null;
        await Client.WaitPost(() =>
        {
            var players = Descendants<KsMinigamePlayersSection>(window.LobbyView).Single();
            button = Descendants<OptionButton>(players).Single();
            otherRow = Descendants<KsTguiTableRow>(players).Single(row => Descendants<Label>(row).Any(label => label.Text == other.Name));
        });

        await Open(button!);
        await OtherPicksAKit(other);

        await Client.WaitPost(() =>
        {
            var players = Descendants<KsMinigamePlayersSection>(window.LobbyView).Single();
            Assert.Multiple(() =>
            {
                Assert.That(Descendants<OptionButton>(players).Single(), Is.SameAs(button), "the viewer's dropdown was replaced");
                Assert.That(button!.OptionsScroll.IsInsideTree, Is.True, "the viewer's open dropdown was closed by someone else's pick");
                Assert.That(otherRow!.Parent, Is.Not.Null, "the other member's row was rebuilt rather than updated");
            });
        });

        await Client.WaitPost(() => window.Close());
    }

    [Test]
    public async Task AnOpenSettingDropdownStaysOpenWhenSomeoneElsePicks()
    {
        var (window, other) = await HostWithOther();

        OptionButton? button = null;
        await Client.WaitPost(() =>
        {
            var players = Descendants<KsMinigamePlayersSection>(window.LobbyView).Single();
            var own = Descendants<OptionButton>(players).ToHashSet();
            button = Descendants<OptionButton>(window.LobbyView).First(candidate => !own.Contains(candidate));
        });

        await Open(button!);
        await OtherPicksAKit(other);

        await Client.WaitPost(() =>
        {
            Assert.That(button!.IsInsideTree, Is.True, "the host's setting dropdown was replaced");
            Assert.That(button.OptionsScroll.IsInsideTree, Is.True, "the host's open setting dropdown was closed by someone else's pick");
            window.Close();
        });
    }

    [Test]
    public async Task AnArmedKickStaysArmedWhenSomeoneElseReadies()
    {
        var (window, other) = await HostWithOther();

        KsTguiConfirmButton? kick = null;
        await Client.WaitPost(() =>
        {
            var players = Descendants<KsMinigamePlayersSection>(window.LobbyView).Single();
            kick = Descendants<KsTguiConfirmButton>(players).Single();
            kick.Press();
            Assert.That(kick.Armed, Is.True);
        });

        await Server.WaitPost(() => Assert.That(Lobbies.SetReady(other, true), Is.Null));
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            Assert.That(kick!.IsInsideTree, Is.True, "the kick button was rebuilt when the other member readied up");
            Assert.That(kick.Armed, Is.True, "the half-confirmed kick was dropped");
            window.Close();
        });
    }
}
