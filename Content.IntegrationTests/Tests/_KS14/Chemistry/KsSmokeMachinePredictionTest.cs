#nullable enable
using Content.Client._KS14.Chemistry.SmokeMachine;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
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

        await Client.WaitPost(() => bui!.SendPredictedMessage(new KsSmokeMachineSetPowerMessage(true)));

        // Every tick until well after the server has acknowledged it, not only the first.
        for (var tick = 0; tick < 15; tick++)
        {
            await Client.WaitAssertion(() =>
                Assert.That(bui!.ShownOn, Is.True, $"The switch must keep showing On (tick {tick})."));
            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() => Assert.That(SComp<KsSmokeMachineComponent>(machine).On, Is.True));
    }
}
