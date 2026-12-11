#nullable enable
using Content.Client._KS14.Chemistry.SmokeMachine;
using System.Reflection;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Power.EntitySystems;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     The smoke machine's window predicts its buttons: pressing the switch shows the new state at once and keeps showing
///         it until the server has answered, instead of flipping back for a round trip.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSmokeMachineBoundUserInterface))]
public sealed class KsSmokeMachinePredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId MachinePrototype = "KsSmokeMachine";

    [Test]
    public async Task PowerSwitchShowsItsStateWhileTheServerCatchesUp()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        EntityUid machine = default;

        await Server.WaitPost(() =>
        {
            human = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, human);
            machine = SEntMan.SpawnEntity(MachinePrototype, map.GridCoords);
            Server.System<SharedPowerReceiverSystem>().SetNeedsPower(machine, false);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(machine, SComp<KsSmokeMachineComponent>(machine).Solution, out var tank, out _), Is.True);
            Assert.That(solutions.TryAddReagent(tank!.Value, "Water", FixedPoint2.New(100)), Is.True);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() => Server.System<SharedUserInterfaceSystem>().OpenUi(machine, KsSmokeMachineUiKey.Key, human));
        await Pair.RunTicksSync(5);

        var clientMachine = CEntMan.GetEntity(SEntMan.GetNetEntity(machine));
        KsSmokeMachineBoundUserInterface? bui = null;
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<SharedUserInterfaceSystem>()
                .TryGetOpenUi(clientMachine, KsSmokeMachineUiKey.Key, out bui), Is.True);
            Assert.That(bui!.ShownOn, Is.False);
        });

        // Press the window's real power button, so the BUI's own wiring is what sends the message.
        var window = (Control) typeof(KsSmokeMachineBoundUserInterface)
            .GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bui)!;
        var powerButton = (Control) window.GetType()
            .GetField("_powerButton", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        await ClickWithoutServer(powerButton);

        // The client alone, so the server can't have handled the press yet.
        await Client.WaitRunTicks(3);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<KsSmokeMachineComponent>(machine).On, Is.False, "Precondition: the server hasn't handled the press."));
        await Client.WaitAssertion(() =>
        {
            Assert.That(bui!.ShownOn, Is.True, "The window must show On before the server has answered.");
            Assert.That(CComp<KsSmokeMachineComponent>(clientMachine).On, Is.True, "The client must have predicted the switch.");
        });

        // Through the acknowledgement.
        for (var tick = 0; tick < 15; tick++)
        {
            await Client.WaitAssertion(() =>
                Assert.That(bui!.ShownOn, Is.True, $"The switch must keep showing On (tick {tick})."));
            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() => Assert.That(SComp<KsSmokeMachineComponent>(machine).On, Is.True));
    }

    /// <summary>
    ///     A click on a control, as the engine delivers it: press, release. Runs no server ticks, so the answer can't have
    ///         come back when it returns.
    /// </summary>
    private async Task ClickWithoutServer(Control control)
    {
        var screenCoords = new ScreenCoordinates(control.GlobalPixelPosition + control.PixelSize / 2, control.Window?.Id ?? default);
        var relativePosition = screenCoords.Position / control.UIScale - control.GlobalPosition;
        var relativePixelPosition = screenCoords.Position - control.GlobalPixelPosition;

        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, screenCoords, default, relativePosition, relativePixelPosition);
            await Client.DoGuiEvent(control, args);
        }
    }
}
