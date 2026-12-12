#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     A running smoke machine puffs smoke, each puff moving its reagents out of the tank (nothing else drains it), and
///         waits while smoke sits on its tile. It stops when it can't run.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedSmokeMachineSystem))]
public sealed class KsSmokeMachineTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly EntProtoId MachinePrototype = "KsSmokeMachine";

    private EntityUid _machine;

    private async Task<Entity<SolutionComponent>> SpawnMachine(FixedPoint2 water)
    {
        var map = await Pair.CreateTestMap();
        Entity<SolutionComponent> tank = default;

        await Server.WaitAssertion(() =>
        {
            _machine = SEntMan.SpawnEntity(MachinePrototype, map.GridCoords);
            Server.System<SharedPowerReceiverSystem>().SetNeedsPower(_machine, false);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(_machine, SComp<KsSmokeMachineComponent>(_machine).Solution, out var tankEntity, out _), Is.True);
            tank = tankEntity!.Value;
            if (water > 0)
                Assert.That(solutions.TryAddReagent(tank, "Water", water), Is.True);
        });

        // The power system works out Powered on its own update.
        await Pair.RunTicksSync(2);
        return tank;
    }

    private void SetPower(bool on)
    {
        SEntMan.EventBus.RaiseLocalEvent(_machine, new KsSmokeMachineSetPowerMessage(on)
        {
            Actor = _machine,
            UiKey = KsSmokeMachineUiKey.Key,
        });
    }

    private int SmokeCount() => SEntMan.EntityQuery<SmokeComponent>().Count();

    [Test]
    public async Task PuffMovesItsReagentsOutOfTheTank()
    {
        var tank = await SpawnMachine(100);
        var tickRate = Server.ResolveDependency<IGameTiming>().TickRate;
        var carryLimit = FixedPoint2.Zero;
        var puffInterval = TimeSpan.Zero;

        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            carryLimit = machine.CarryLimit;
            puffInterval = machine.PuffInterval;
            SetPower(true);
            Assert.That(machine.On, Is.True, "A filled, anchored, powered machine must switch on.");
        });

        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SmokeCount(), Is.GreaterThan(0), "A running machine must puff smoke.");
            Assert.That(tank.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.New(100) - carryLimit),
                "A puff must take what it carries out of the tank.");
        });

        // Its smoke still sits on the tile, so the puffs after it wait, and a waiting puff takes nothing. Nor does
        // anything else drain the tank.
        await Pair.RunTicksSync((int)(3 * puffInterval.TotalSeconds * tickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(tank.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.New(100) - carryLimit),
                "A puff that waits for the smoke to clear must not take anything, and the tank must not drain on its own.");
            Assert.That(SComp<KsSmokeMachineComponent>(_machine).On, Is.True);
        });
    }

    [Test]
    public async Task SwitchesOffWhenTheLastPuffEmptiesTheTank()
    {
        var tank = await SpawnMachine(0);
        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            // Exactly one puff's worth.
            Assert.That(solutions.TryAddReagent(tank, "Water", machine.CarryLimit), Is.True);
            SetPower(true);
        });

        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(tank.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SComp<KsSmokeMachineComponent>(_machine).On, Is.False, "A dry machine must switch itself off.");
        });
    }

    [Test]
    public async Task SettingOnIsIdempotent()
    {
        await SpawnMachine(50);
        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            SetPower(true);
            SetPower(true);
            Assert.That(machine.On, Is.True, "Asking for on twice (a replayed message) must not turn it off.");
            SetPower(false);
            SetPower(false);
            Assert.That(machine.On, Is.False);
        });
    }

    [Test]
    public async Task WiderRangeFillsMoreTiles()
    {
        await SpawnMachine(0);
        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            var narrow = KsSharedSmokeMachineSystem.PuffTiles(machine);
            SEntMan.EventBus.RaiseLocalEvent(_machine, new KsSmokeMachineSetSettingMessage(machine.MaxSetting)
            {
                Actor = _machine,
                UiKey = KsSmokeMachineUiKey.Key,
            });
            Assert.That(KsSharedSmokeMachineSystem.PuffTiles(machine), Is.GreaterThan(narrow));
        });
    }

    [Test]
    public async Task WontRunEmptyAndStopsWhenUnanchored()
    {
        await SpawnMachine(0);

        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            SetPower(true);
            Assert.That(machine.On, Is.False, "An empty machine must not switch on.");
        });

        await SpawnMachine(50);
        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            SetPower(true);
            Assert.That(machine.On, Is.True);

            SEntMan.System<SharedTransformSystem>().Unanchor(_machine);
            Assert.That(machine.On, Is.False, "Unanchoring must switch the machine off.");
        });
    }
}
