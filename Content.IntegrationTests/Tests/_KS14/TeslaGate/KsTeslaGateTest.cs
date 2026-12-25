#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Server._KS14.TeslaGate;
using Content.Server.AlertLevel;
using Content.Shared._KS14.TeslaGate;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Station.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.TeslaGate;

/// <summary>
///     The tesla gate's alert-level handling, its shock lifetime, its garrison standby and its power from the
///         containment bus. The gates, mobs and factions here are the test's own: the numbers are read back from them.
/// </summary>
[TestFixture]
[TestOf(typeof(TeslaGateSystem))]
public sealed partial class KsTeslaGateTest : GameTest
{
    private readonly EntProtoId _gate = "KsTestGate";
    private readonly EntProtoId _garrisonGate = "KsTestGarrisonGate";
    private readonly EntProtoId _victim = "KsTestGateVictim";
    private readonly EntProtoId _garrisonMob = "KsTestGateGarrisonMob";
    private readonly EntProtoId _outsiderMob = "KsTestGateOutsiderMob";
    private readonly EntProtoId _busGenerator = "KsTestGateBusGenerator";
    private readonly EntProtoId _busInjector = "KsTestGateBusInjector";
    private readonly EntProtoId _wall = Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers.TestWall;

    private static readonly EntProtoId CablePrototype = "CableApcExtension";
    private static readonly EntProtoId BusFedGatePrototype = "KsTeslaGateBusFed";

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcFaction
  id: KsTestGateGarrison

- type: npcFaction
  id: KsTestGateOutsider

- type: entity
  id: KsTestGate
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: '-0.4, -0.4, 0.4, 0.4'
        hard: false
        mask:
        - MobMask
        layer:
        - AirlockLayer
  - type: Appearance
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
    needsPower: false
  - type: TeslaGate
    enabled: true
    pulseInterval: 1
    shockLength: 0.5
    shockDamage:
      types:
        Shock: 10

- type: entity
  parent: KsTestGate
  id: KsTestGarrisonGate
  components:
  - type: TeslaGateGarrison
    factions:
    - KsTestGateGarrison
    detectionRadius: 4
    holdTime: 2
    telegraphTime: 1
    checkInterval: 0.1

- type: entity
  id: KsTestGateVictim
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.2
        density: 100
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      5000: Critical
      10000: Dead
  - type: Damageable
  - type: Injurable
    damageContainer: Biological

- type: entity
  parent: KsTestGateVictim
  id: KsTestGateGarrisonMob
  components:
  - type: NpcFactionMember
    factions:
    - KsTestGateGarrison

- type: entity
  parent: KsTestGateVictim
  id: KsTestGateOutsiderMob
  components:
  - type: NpcFactionMember
    factions:
    - KsTestGateOutsider

- type: entity
  id: KsTestGateBusGenerator
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      output:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 10000
    supplyRampRate: 10000
    supplyRampTolerance: 10000
  - type: KsPowerSwitch

- type: entity
  id: KsTestGateBusInjector
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
    powerLoad: 500
  - type: ExtensionCableReceiver
    receptionRange: 0
  - type: KsPowerSwitch
  - type: KsPowerBusSource
";

    private async Task<Entity<MapGridComponent>> BuildFloor(int width)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < width; x++)
            {
                for (var y = 0; y < 3; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }
        });

        return testMap.Grid;
    }

    private EntityUid SpawnAt(EntProtoId prototype, Entity<MapGridComponent> grid, float x, float y = 1.5f)
        => SEntMan.SpawnEntity(prototype, new EntityCoordinates(grid.Owner, x, y));

    private int Ticks(TimeSpan duration)
        => (int) Math.Ceiling(duration.TotalSeconds * Server.Timing.TickRate) + 2;

    /// <summary>
    ///     Runs ticks until the condition holds; false if it never did within the cap.
    /// </summary>
    private async Task<bool> RunUntil(Func<bool> condition, TimeSpan cap)
    {
        for (var i = 0; i < Ticks(cap); i++)
        {
            var done = false;
            await Server.WaitPost(() => done = condition());
            if (done)
                return true;

            await Pair.RunTicksSync(1);
        }

        return false;
    }

    private float Damage(EntityUid mob) => (float) SEntMan.System<DamageableSystem>().GetTotalDamage(mob);

    public enum GateGrid
    {
        /// <summary>The station whose alert level changed owns the gate's grid.</summary>
        SameStation,

        /// <summary>No station owns it: a shuttle, or a piece split off.</summary>
        NoStation,

        /// <summary>Another station owns it.</summary>
        OtherStation,

        /// <summary>A raid facility.</summary>
        RaidFacility,
    }

    /// <summary>
    ///     A station's alert level switches the gates on its own grids and on no station's, as gates always followed it, but
    ///         not another station's, nor a raid facility's.
    /// </summary>
    [TestCase(GateGrid.SameStation, true)]
    [TestCase(GateGrid.NoStation, true)]
    [TestCase(GateGrid.OtherStation, false)]
    [TestCase(GateGrid.RaidFacility, false)]
    public async Task AlertLevelSwitchesOnlyItsOwnAndUnownedGates(GateGrid gateGrid, bool follows)
    {
        var grid = await BuildFloor(4);
        EntityUid gate = default;
        EntityUid station = default;

        await Server.WaitPost(() =>
        {
            gate = SpawnAt(_gate, grid, 1.5f);
            SEntMan.System<SharedTeslaGateSystem>().Disable((gate, SComp<TeslaGateComponent>(gate)));

            // Stations on no map; the alert handler only needs one to carry an alert level, and a grid to name it.
            station = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            SEntMan.AddComponent<AlertLevelComponent>(station);

            switch (gateGrid)
            {
                case GateGrid.SameStation:
                    SEntMan.AddComponent<StationMemberComponent>(grid.Owner).Station = station;
                    break;
                case GateGrid.OtherStation:
                    var otherStation = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
                    SEntMan.AddComponent<StationMemberComponent>(grid.Owner).Station = otherStation;
                    break;
                case GateGrid.RaidFacility:
                    SEntMan.AddComponent<KsRaidFacilityComponent>(grid.Owner);
                    break;
            }
        });

        Assert.That(SComp<TeslaGateComponent>(gate).EnabledAlertLevels, Does.Contain("red"), "precondition: a red alert would switch the gate on");

        await Server.WaitPost(() =>
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new AlertLevelChangedEvent(station, "red")));
        await Pair.RunTicksSync(2);

        Assert.That(SComp<TeslaGateComponent>(gate).Enabled, Is.EqualTo(follows), follows
            ? $"a gate on a grid with {gateGrid} did not follow the alert level"
            : $"a gate on a grid with {gateGrid} followed another station's alert level");
    }

    [Test]
    public async Task PowerLossEndsShockEvenWithSafetyWireCut()
    {
        var grid = await BuildFloor(4);
        EntityUid gate = default;
        await Server.WaitPost(() => gate = SpawnAt(_gate, grid, 1.5f));

        var gateComponent = SComp<TeslaGateComponent>(gate);
        Assert.That(await RunUntil(() => gateComponent.CurrentlyShocking, gateComponent.PulseInterval * 3), "precondition: the gate pulses");

        await Server.WaitPost(() =>
        {
            gateComponent.IsTimerWireCut = true;
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(gate, true);
        });

        Assert.That(await RunUntil(() => !gateComponent.CurrentlyShocking, gateComponent.ShockLength * 4),
            "a gate that lost power with its safety wire cut mid-shock stayed live");
    }

    private sealed record GarrisonRig(Entity<MapGridComponent> Grid, EntityUid Gate, EntityUid Victim)
    {
        public TeslaGateComponent GateComponent = default!;
        public TeslaGateGarrisonComponent GarrisonComponent = default!;
    }

    private async Task<GarrisonRig> BuildGarrisonRig()
    {
        var grid = await BuildFloor(10);
        EntityUid gate = default;
        EntityUid victim = default;
        await Server.WaitPost(() =>
        {
            gate = SpawnAt(_garrisonGate, grid, 1.5f);
            victim = SpawnAt(_victim, grid, 1.5f);
        });

        var rig = new GarrisonRig(grid, gate, victim)
        {
            GateComponent = SComp<TeslaGateComponent>(gate),
            GarrisonComponent = SComp<TeslaGateGarrisonComponent>(gate),
        };

        Assert.That(await RunUntil(() => Damage(victim) > 0, rig.GateComponent.PulseInterval * 4),
            "precondition: a gate with no garrison nearby shocks a mob standing on it");
        return rig;
    }

    [Test]
    public async Task LivingGarrisonMobStandsGateDownThenItArmsAgain()
    {
        var rig = await BuildGarrisonRig();
        var garrison = rig.GarrisonComponent;
        var gate = rig.GateComponent;
        var appearance = SEntMan.System<SharedAppearanceSystem>();
        EntityUid garrisonMob = default;

        await Server.WaitPost(() => garrisonMob = SpawnAt(_garrisonMob, rig.Grid, 4.5f));

        Assert.That(await RunUntil(() => garrison.Phase == TeslaGateGarrisonPhase.Standby, garrison.CheckInterval * 6),
            "a living garrison mob in range did not put the gate into standby");

        await Server.WaitPost(() =>
        {
            Assert.That(appearance.TryGetData<TeslaGateGarrisonVisualState>(rig.Gate, TeslaGateGarrisonVisuals.State, out var visual), Is.True);
            Assert.That(visual, Is.EqualTo(TeslaGateGarrisonVisualState.Standby), "standby is not visible");
        });

        // Let any shock already in progress end, then nothing may be shocked for several pulse intervals.
        await Pair.RunTicksSync(Ticks(gate.ShockLength));
        var damageDuringStandby = Damage(rig.Victim);
        await Pair.RunTicksSync(Ticks(gate.PulseInterval * 4));
        Assert.That(Damage(rig.Victim), Is.EqualTo(damageDuringStandby), "the gate shocked while a garrison mob was near");
        Assert.That(gate.CurrentlyShocking, Is.False);

        await Server.WaitPost(() => SEntMan.DeleteEntity(garrisonMob));

        Assert.That(await RunUntil(() => garrison.Phase == TeslaGateGarrisonPhase.Hold, garrison.CheckInterval * 6), "no hold after the garrison left");
        await Pair.RunTicksSync(Ticks(gate.PulseInterval * 2));
        Assert.That(garrison.Phase, Is.Not.EqualTo(TeslaGateGarrisonPhase.Live), "the gate went live before the hold time passed");
        Assert.That(Damage(rig.Victim), Is.EqualTo(damageDuringStandby), "the gate shocked during the hold");

        Assert.That(await RunUntil(() => garrison.Phase == TeslaGateGarrisonPhase.Telegraph, garrison.HoldTime + garrison.CheckInterval * 6), "no telegraph after the hold");
        await Server.WaitPost(() =>
        {
            Assert.That(appearance.TryGetData<TeslaGateGarrisonVisualState>(rig.Gate, TeslaGateGarrisonVisuals.State, out var visual), Is.True);
            Assert.That(visual, Is.EqualTo(TeslaGateGarrisonVisualState.Telegraph), "the arming telegraph is not visible");
        });
        Assert.That(Damage(rig.Victim), Is.EqualTo(damageDuringStandby), "the gate shocked while telegraphing");

        Assert.That(await RunUntil(() => garrison.Phase == TeslaGateGarrisonPhase.Live, garrison.TelegraphTime + garrison.CheckInterval * 6), "the gate never went live again");
        Assert.That(await RunUntil(() => Damage(rig.Victim) > damageDuringStandby, gate.PulseInterval * 4), "the gate did not shock again once live");
    }

    [Test]
    public async Task GarrisonMobReturningDuringHoldKeepsGateDown()
    {
        var rig = await BuildGarrisonRig();
        var garrison = rig.GarrisonComponent;
        EntityUid garrisonMob = default;

        await Server.WaitPost(() => garrisonMob = SpawnAt(_garrisonMob, rig.Grid, 4.5f));
        Assert.That(await RunUntil(() => garrison.Phase == TeslaGateGarrisonPhase.Standby, garrison.CheckInterval * 6));

        await Server.WaitPost(() => SEntMan.DeleteEntity(garrisonMob));
        Assert.That(await RunUntil(() => garrison.Phase == TeslaGateGarrisonPhase.Hold, garrison.CheckInterval * 6));

        await Server.WaitPost(() => SpawnAt(_garrisonMob, rig.Grid, 4.5f));
        Assert.That(await RunUntil(() => garrison.Phase == TeslaGateGarrisonPhase.Standby, garrison.CheckInterval * 6),
            "a garrison mob coming back during the hold did not put the gate back into standby");
    }

    public enum NotGarrison
    {
        OutsiderInRange,
        DeadGarrisonMobInRange,
        GarrisonMobOutOfRange,
    }

    [Test]
    [TestCase(NotGarrison.OutsiderInRange)]
    [TestCase(NotGarrison.DeadGarrisonMobInRange)]
    [TestCase(NotGarrison.GarrisonMobOutOfRange)]
    public async Task OnlyLivingGarrisonMobsInRangeStandTheGateDown(NotGarrison kind)
    {
        var rig = await BuildGarrisonRig();
        var garrison = rig.GarrisonComponent;
        var distance = kind == NotGarrison.GarrisonMobOutOfRange ? garrison.DetectionRadius + 2f : 3f;

        await Server.WaitPost(() =>
        {
            var mob = SpawnAt(kind == NotGarrison.OutsiderInRange ? _outsiderMob : _garrisonMob, rig.Grid, 1.5f + distance);
            if (kind == NotGarrison.DeadGarrisonMobInRange)
                SEntMan.System<MobStateSystem>().ChangeMobState(mob, MobState.Dead);
        });

        var damageBefore = Damage(rig.Victim);
        Assert.That(await RunUntil(() => garrison.Phase != TeslaGateGarrisonPhase.Live, garrison.CheckInterval * 8), Is.False,
            $"{kind} stood the gate down");
        Assert.That(await RunUntil(() => Damage(rig.Victim) > damageBefore, rig.GateComponent.PulseInterval * 4), "the gate stopped shocking");
    }

    /// <summary>
    ///     A living garrison mob in range stands the gate down only in sight of it: one behind a wall holds nothing open.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task GarrisonMobBehindAWallDoesNotStandTheGateDown(bool wall)
    {
        var rig = await BuildGarrisonRig();
        var garrison = rig.GarrisonComponent;
        const float mobX = 4.5f;
        Assert.That(garrison.DetectionRadius, Is.GreaterThan(mobX - 1.5f), "the test's own setup: the mob is in range");

        await Server.WaitPost(() =>
        {
            if (wall)
            {
                for (var y = 0; y < 3; y++)
                {
                    SpawnAt(_wall, rig.Grid, 3.5f, y + 0.5f);
                }
            }

            SpawnAt(_garrisonMob, rig.Grid, mobX);
        });

        var stoodDown = await RunUntil(() => garrison.Phase != TeslaGateGarrisonPhase.Live, garrison.CheckInterval * 8);
        Assert.That(stoodDown, Is.EqualTo(!wall), wall
            ? "a garrison mob behind a wall stood the gate down"
            : "a garrison mob in range, in plain sight, did not stand the gate down");
    }

    [Test]
    public async Task GateFedByTheBusFollowsThePlant()
    {
        var grid = await BuildFloor(6);
        EntityUid generator = default;
        EntityUid gate = default;

        await Server.WaitPost(() =>
        {
            SpawnAt(CablePrototype, grid, 0.5f);
            SpawnAt(CablePrototype, grid, 1.5f);
            generator = SpawnAt(_busGenerator, grid, 0.5f);
            SpawnAt(_busInjector, grid, 1.5f);
            // Out of reach of the plant's cable, so only the bus can feed it.
            gate = SpawnAt(BusFedGatePrototype, grid, 5.5f);
        });

        var gateComponent = SComp<TeslaGateComponent>(gate);
        var powerSystem = SEntMan.System<SharedPowerReceiverSystem>();
        var switchSystem = Server.System<KsPowerSwitchSystem>();

        Assert.That(await RunUntil(() => gateComponent.Enabled && powerSystem.IsPowered(gate), TimeSpan.FromSeconds(2)),
            "a bus-fed gate that starts enabled did not come on with the bus");

        await Server.WaitPost(() => switchSystem.SetOn(generator, false));
        Assert.That(await RunUntil(() => !gateComponent.Enabled && !powerSystem.IsPowered(gate), TimeSpan.FromSeconds(2)),
            "the gate stayed on after the bus died");

        await Server.WaitPost(() => switchSystem.SetOn(generator, true));
        Assert.That(await RunUntil(() => gateComponent.Enabled && powerSystem.IsPowered(gate), TimeSpan.FromSeconds(2)),
            "the gate did not come back with the bus");
    }
}
