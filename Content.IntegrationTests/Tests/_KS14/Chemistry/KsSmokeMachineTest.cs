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
///     A running smoke machine puffs smoke carrying its tank's reagents and drains its tank every second at its range's
///         rate. It stops when it can't run.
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

    private void Toggle()
    {
        SEntMan.EventBus.RaiseLocalEvent(_machine, new KsSmokeMachineTogglePowerMessage
        {
            Actor = _machine,
            UiKey = KsSmokeMachineUiKey.Key,
        });
    }

    private int SmokeCount() => SEntMan.EntityQuery<SmokeComponent>().Count();

    [Test]
    public async Task PuffsAndDrainsBySettingWhileRunning()
    {
        var tank = await SpawnMachine(100);
        var tickRate = Server.ResolveDependency<IGameTiming>().TickRate;
        var usePerSecond = FixedPoint2.Zero;
        var drainInterval = TimeSpan.Zero;

        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            SEntMan.EventBus.RaiseLocalEvent(_machine, new KsSmokeMachineSetSettingMessage(machine.MaxSetting)
            {
                Actor = _machine,
                UiKey = KsSmokeMachineUiKey.Key,
            });
            Assert.That(machine.Setting, Is.EqualTo(machine.MaxSetting));
            usePerSecond = KsSharedSmokeMachineSystem.UsePerSecond(machine);
            drainInterval = machine.DrainInterval;
            Toggle();
            Assert.That(machine.On, Is.True, "A filled, anchored, powered machine must switch on.");
        });

        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SmokeCount(), Is.GreaterThan(0), "A running machine must puff smoke."));

        // It keeps draining while its smoke lingers, at its setting's rate, within one drain step either way.
        const int drains = 4;
        await Pair.RunTicksSync((int)(drains * drainInterval.TotalSeconds * tickRate));
        await Server.WaitAssertion(() =>
        {
            var used = (FixedPoint2.New(100) - tank.Comp.Solution.Volume).Float();
            var perDrain = (usePerSecond * (float) drainInterval.TotalSeconds).Float();
            Assert.That(used, Is.InRange(perDrain * (drains - 1) - 0.01f, perDrain * (drains + 1) + 0.01f),
                "A running machine must use its setting's rate every second.");
        });
    }

    [Test]
    public async Task WiderRangeDrainsFaster()
    {
        await SpawnMachine(0);
        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            var narrow = KsSharedSmokeMachineSystem.UsePerSecond(machine);
            SEntMan.EventBus.RaiseLocalEvent(_machine, new KsSmokeMachineSetSettingMessage(machine.MaxSetting)
            {
                Actor = _machine,
                UiKey = KsSmokeMachineUiKey.Key,
            });
            Assert.That(KsSharedSmokeMachineSystem.UsePerSecond(machine), Is.GreaterThan(narrow));
        });
    }

    [Test]
    public async Task WontRunEmptyAndStopsWhenUnanchored()
    {
        await SpawnMachine(0);

        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            Toggle();
            Assert.That(machine.On, Is.False, "An empty machine must not switch on.");
        });

        await SpawnMachine(50);
        await Server.WaitAssertion(() =>
        {
            var machine = SComp<KsSmokeMachineComponent>(_machine);
            Toggle();
            Assert.That(machine.On, Is.True);

            SEntMan.System<SharedTransformSystem>().Unanchor(_machine);
            Assert.That(machine.On, Is.False, "Unanchoring must switch the machine off.");
        });
    }
}
