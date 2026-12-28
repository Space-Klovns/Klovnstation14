#nullable enable
#pragma warning disable RA0002 // the test sets component state by hand
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.MassDriver.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.MassDriver;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared.DeviceLinking;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MassDriver;

/// <summary>
///     The console window shows the linked driver as it is, and changes it only when the player does.
/// </summary>
[TestOf(typeof(MassDriverConsoleBoundUserInterface))]
public sealed class KsMassDriverConsoleTest : GameTest
{
    private static readonly EntProtoId Human = "MobHuman";
    private readonly EntProtoId _driver = "KsMassDriverConsoleTestDriver";
    private readonly EntProtoId _console = "KsMassDriverConsoleTestConsole";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // A minimum above zero, where a new slider starts, so that setting the limits moves the value.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsMassDriverConsoleTestDriver
  components:
  - type: DeviceLinkSink
    ports:
    - MassDriverConsoleReceiver
  - type: MassDriver
    mode: Manual
    minThrowDistance: 2
    maxThrowDistance: 20
    minThrowSpeed: 3
    maxThrowSpeed: 30

- type: entity
  id: KsMassDriverConsoleTestConsole
  components:
  - type: DeviceLinkSource
    ports:
    - MassDriverConsoleSender
  - type: MassDriverConsole
  - type: UserInterface
    interfaces:
      enum.MassDriverConsoleUiKey.Key:
        type: MassDriverConsoleBoundUserInterface
";

    [Test]
    public async Task OpeningTheConsoleChangesNoDriver()
    {
        var consoleUid = await SpawnConsole();
        var firstUid = await SpawnDriver(consoleUid, distance: 5f, speed: 10f);
        var secondUid = await SpawnDriver(consoleUid, distance: 12f, speed: 20f);

        var menu = await OpenConsole(consoleUid);
        await RunTicksSync(10);
        await AssertDriver(firstUid, 5f, 10f);
        await AssertDriver(secondUid, 12f, 20f);

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(menu.ThrowDistanceSlider.Value, Is.EqualTo(5f));
                Assert.That(menu.ThrowSpeedSlider.Value, Is.EqualTo(10f));
            });
        });
    }

    [Test]
    public async Task ThePlayersChangeReachesEveryDriver()
    {
        var consoleUid = await SpawnConsole();
        var firstUid = await SpawnDriver(consoleUid, distance: 5f, speed: 10f);
        var secondUid = await SpawnDriver(consoleUid, distance: 12f, speed: 20f);
        var menu = await OpenConsole(consoleUid);

        await SendMouse(menu.ThrowDistanceSlider, BoundKeyState.Down);
        await SendMouse(menu.ThrowDistanceSlider, BoundKeyState.Up);

        float chosen = default;
        await Client.WaitAssertion(() =>
        {
            chosen = menu.ThrowDistanceSlider.Value;
            Assert.That(chosen, Is.Not.EqualTo(5f).And.Not.EqualTo(12f), "the click did not move the slider, or letting go put the old value back");
            Assert.That(CComp<MassDriverComponent>(ToClientUid(firstUid)).CurrentThrowDistance, Is.EqualTo(chosen), "the change was not predicted");
        });

        await RunTicksSync(10);
        await AssertDriver(firstUid, chosen, 10f);
        await AssertDriver(secondUid, chosen, 20f);
        await Client.WaitAssertion(() => Assert.That(menu.ThrowDistanceSlider.Value, Is.EqualTo(chosen)));
    }

    [Test]
    public async Task AnOpenConsoleShowsAnotherPlayersChange()
    {
        var consoleUid = await SpawnConsole();
        await SpawnDriver(consoleUid, distance: 5f, speed: 10f);
        var menu = await OpenConsole(consoleUid);

        await ChangeAsAnotherPlayer(consoleUid, distance: 7f, speed: 17f, MassDriverMode.Auto);

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(menu.ThrowDistanceSlider.Value, Is.EqualTo(7f));
                Assert.That(menu.ThrowDistanceCurrentValue.Text, Does.StartWith("7 "));
                Assert.That(menu.ThrowSpeedSlider.Value, Is.EqualTo(17f));
                Assert.That(menu.ThrowSpeedCurrentValue.Text, Does.StartWith("17 "));
                Assert.That(menu.AutoModeButton.Disabled, Is.True, "the mode shown as chosen");
                Assert.That(menu.LaunchButton.Disabled, Is.True, "an automatic driver has no launch button");
            });
        });
    }

    [Test]
    public async Task AHeldSliderIsNotOverwritten()
    {
        var consoleUid = await SpawnConsole();
        await SpawnDriver(consoleUid, distance: 5f, speed: 10f);
        var menu = await OpenConsole(consoleUid);

        await SendMouse(menu.ThrowDistanceSlider, BoundKeyState.Down);
        await RunTicksSync(10);
        var held = 0f;
        await Client.WaitPost(() => held = menu.ThrowDistanceSlider.Value);
        Assert.That(held, Is.Not.EqualTo(7f));

        await ChangeAsAnotherPlayer(consoleUid, distance: 7f, speed: 17f, MassDriverMode.Manual);
        await Client.WaitAssertion(() =>
        {
            Assert.That(menu.ThrowDistanceSlider.Value, Is.EqualTo(held), "the slider moved under the player's hand");
            Assert.That(menu.ThrowSpeedSlider.Value, Is.EqualTo(17f), "the slider nobody holds still follows the driver");
        });

        await SendMouse(menu.ThrowDistanceSlider, BoundKeyState.Up);
        await Client.WaitAssertion(() => Assert.That(menu.ThrowDistanceSlider.Value, Is.EqualTo(7f), "the released slider did not catch up"));
    }

    [Test]
    public async Task AnUnlinkedConsoleAsksForADriver()
    {
        var consoleUid = await SpawnConsole();
        var menu = await OpenConsole(consoleUid);
        await Client.WaitAssertion(() => Assert.That(menu.DisabledPanel.Visible, "opened with no driver linked"));

        var driverUid = await SpawnDriver(consoleUid, distance: 5f, speed: 10f);
        await Client.WaitAssertion(() =>
        {
            Assert.That(menu.DisabledPanel.Visible, Is.False, "a driver was linked while the window was open");
            Assert.That(menu.ThrowDistanceSlider.Value, Is.EqualTo(5f));
        });

        await Server.WaitPost(() => SEntMan.System<SharedDeviceLinkSystem>().RemoveSinkFromSource(consoleUid, driverUid));
        await RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(menu.DisabledPanel.Visible, "the driver was unlinked while the window was open"));
    }

    private async Task<EntityUid> SpawnConsole()
    {
        var map = await Pair.CreateTestMap();
        EntityUid consoleUid = default;
        await Server.WaitPost(() =>
        {
            consoleUid = SEntMan.SpawnEntity(_console, map.GridCoords);
            var userUid = SEntMan.SpawnEntity(Human, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
        });
        await RunTicksSync(10);
        return consoleUid;
    }

    /// <summary>Links a new driver to the console, set as given.</summary>
    private async Task<EntityUid> SpawnDriver(EntityUid consoleUid, float distance, float speed)
    {
        EntityUid driverUid = default;
        await Server.WaitPost(() =>
        {
            driverUid = SEntMan.SpawnEntity(_driver, SComp<TransformComponent>(consoleUid).Coordinates);
            var driverComponent = SComp<MassDriverComponent>(driverUid);
            driverComponent.CurrentThrowDistance = distance;
            driverComponent.CurrentThrowSpeed = speed;
            SEntMan.Dirty(driverUid, driverComponent);
            SEntMan.System<SharedDeviceLinkSystem>().LinkDefaults(null, consoleUid, driverUid);
        });
        await RunTicksSync(10);
        return driverUid;
    }

    private async Task<MassDriverConsoleMenu> OpenConsole(EntityUid consoleUid)
    {
        await Server.WaitPost(() => SEntMan.System<SharedUserInterfaceSystem>()
            .OpenUi(consoleUid, MassDriverConsoleUiKey.Key, ServerSession!.AttachedEntity!.Value));
        await RunTicksSync(10);

        MassDriverConsoleMenu menu = default!;
        await Client.WaitPost(() => menu = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<MassDriverConsoleMenu>().Single());
        return menu;
    }

    private async Task ChangeAsAnotherPlayer(EntityUid consoleUid, float distance, float speed, MassDriverMode mode)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.EventBus.RaiseLocalEvent(consoleUid, new MassDriverThrowDistanceMessage(distance));
            SEntMan.EventBus.RaiseLocalEvent(consoleUid, new MassDriverThrowSpeedMessage(speed));
            SEntMan.EventBus.RaiseLocalEvent(consoleUid, new MassDriverModeMessage(mode));
        });
        await RunTicksSync(10);
    }

    private Task AssertDriver(EntityUid driverUid, float distance, float speed)
    {
        return Server.WaitAssertion(() =>
        {
            var driverComponent = SComp<MassDriverComponent>(driverUid);
            Assert.Multiple(() =>
            {
                Assert.That(driverComponent.CurrentThrowDistance, Is.EqualTo(distance), "distance");
                Assert.That(driverComponent.CurrentThrowSpeed, Is.EqualTo(speed), "speed");
            });
        });
    }

    /// <summary>Presses or lets go of the mouse over the middle of the slider.</summary>
    private Task SendMouse(Slider slider, BoundKeyState keyState)
    {
        var position = slider.PixelSize / 2;
        return Client.DoGuiEvent(slider, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, keyState,
            new ScreenCoordinates(slider.GlobalPixelPosition + position, default), true, position / slider.UIScale, position));
    }
}
