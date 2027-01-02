#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Physics;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Whether an NPC could hit something goes by what its gun's next shot collides with, not by what it can see or by what
///         would stop a hand. Glass is the case that matters: it stops a bullet, and lets through lasers and some bolts.
/// </summary>
public sealed partial class KsNpcLineOfFireTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Rifle = "KsLineOfFireTestRifle";
    private const string Laser = "KsLineOfFireTestLaser";
    private const string Bolter = "KsLineOfFireTestBolter";
    private const string PassingBolter = "KsLineOfFireTestPassingBolter";
    private const string SolidBolter = "KsLineOfFireTestSolidBolter";
    private const string Glass = "KsLineOfFireTestGlass";
    private const string Wall = "KsLineOfFireTestWall";
    private const string Shooter = "KsLineOfFireTestShooter";
    private const string Turret = "KsLineOfFireTestTurret";

    /// <summary>
    ///     Longer than ranged combat takes to look again.
    /// </summary>
    private const int LookTicks = 30;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsLineOfFireTestTurret
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.45,-0.45,0.45,0.45""
        mask:
        - MachineMask
        layer:
        - MachineLayer

# The shooting half of the gun combat compound, with only what these tests are about: pick a hostile in sight, close to
#   range on a line of fire, and shoot.
- type: utilityQuery
  id: KsLineOfFireTestTargets
  query:
  - !type:NearbyHostilesQuery
  considerations:
  - !type:TargetIsAliveCon
    curve: !type:BoolCurve
  - !type:TargetAccessibleCon
    curve: !type:BoolCurve
  - !type:TargetInLOSOrCurrentCon
    curve: !type:BoolCurve

- type: htnCompound
  id: KsLineOfFireTestCombat
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:UtilityOperator
        proto: KsLineOfFireTestTargets
    - !type:HTNPrimitiveTask
      operator: !type:MoveToOperator
        shutdownState: PlanFinished
        pathfindInPlanning: true
        removeKeyOnFinish: false
        targetKey: TargetCoordinates
        pathfindKey: TargetPathfind
        stopOnLineOfSight: true
        requireLosForRangeCheck: true
        lineOfFire: true
        rangeKey: RangedRange
    - !type:HTNPrimitiveTask
      preconditions:
      - !type:KeyExistsPrecondition
        key: Target
      operator: !type:GunOperator
        targetKey: Target
      services:
      - !type:UtilityService
        id: RangedService
        proto: KsLineOfFireTestTargets
        key: Target

- type: entity
  id: KsLineOfFireTestBullet
  components:
  - type: Physics
  - type: Fixtures
    fixtures:
      projectile:
        shape: !type:PhysShapeCircle
          radius: 0.1
        mask:
        - Impassable
        - BulletImpassable

- type: entity
  id: KsLineOfFireTestCartridge
  components:
  - type: CartridgeAmmo
    proto: KsLineOfFireTestBullet

- type: entity
  id: KsLineOfFireTestEnergyBolt
  components:
  - type: Physics
  - type: Fixtures
    fixtures:
      projectile:
        shape: !type:PhysShapeCircle
          radius: 0.1
        mask:
        - Opaque

# Stopped by glass, as a bullet is, unless it passes what isn't opaque, as a laser bolt does.
- type: entity
  id: KsLineOfFireTestSolidBolt
  components:
  - type: Physics
  - type: Fixtures
    fixtures:
      projectile:
        shape: !type:PhysShapeCircle
          radius: 0.1
        mask:
        - Opaque
        - Impassable

- type: entity
  parent: KsLineOfFireTestSolidBolt
  id: KsLineOfFireTestPassingBolt
  components:
  - type: KsPassesTransparent

- type: entity
  id: KsLineOfFireTestBeam
  components:
  - type: HitscanBasicRaycast

- type: entity
  id: KsLineOfFireTestRifle
  components:
  - type: Item
  - type: Gun
  - type: BallisticAmmoProvider
    proto: KsLineOfFireTestCartridge
    capacity: 10

- type: entity
  id: KsLineOfFireTestLaser
  components:
  - type: Item
  - type: Gun
  - type: Battery
    maxCharge: 1000
    startingCharge: 1000
  - type: BatteryAmmoProvider
    proto: KsLineOfFireTestBeam

- type: entity
  id: KsLineOfFireTestBolter
  components:
  - type: Item
  - type: Gun
  - type: Battery
    maxCharge: 1000
    startingCharge: 1000
  - type: BatteryAmmoProvider
    proto: KsLineOfFireTestEnergyBolt

- type: entity
  id: KsLineOfFireTestPassingBolter
  components:
  - type: Item
  - type: Gun
  - type: Battery
    maxCharge: 1000
    startingCharge: 1000
  - type: BatteryAmmoProvider
    proto: KsLineOfFireTestPassingBolt

- type: entity
  id: KsLineOfFireTestSolidBolter
  components:
  - type: Item
  - type: Gun
  - type: Battery
    maxCharge: 1000
    startingCharge: 1000
  - type: BatteryAmmoProvider
    proto: KsLineOfFireTestSolidBolt

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsLineOfFireTestShooter
  components:
  - type: Hands
  - type: CombatMode

- type: entity
  parent: KsLineOfFireTestShooter
  id: KsLineOfFireTestWalker
  components:
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier

- type: entity
  id: KsLineOfFireTestGlass
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: -0.5,-0.5,0.5,0.5
        layer:
        - GlassLayer

- type: entity
  id: KsLineOfFireTestWall
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: -0.5,-0.5,0.5,0.5
        layer:
        - WallLayer
";

    /// <summary>
    ///     What is fired, by way of what it is fired from: rounds in a cartridge, or a battery's beam or bolt.
    /// </summary>
    [TestCase(Rifle, CollisionGroup.Impassable | CollisionGroup.BulletImpassable)]
    [TestCase(Laser, CollisionGroup.Opaque)]
    [TestCase(Bolter, CollisionGroup.Opaque)]
    [TestCase(SolidBolter, CollisionGroup.Opaque | CollisionGroup.Impassable)]
    [TestCase(PassingBolter, CollisionGroup.Opaque)]
    public async Task TestShotMaskIsWhatTheShotCollidesWith(string gun, CollisionGroup shotMask)
    {
        var (entManager, shooterUid, _) = await SetUp(gun);

        await Pair.Server.WaitAssertion(() =>
            Assert.That(entManager.System<NpcLineOfFireSystem>().GetShotMask(shooterUid), Is.EqualTo(shotMask)));
    }

    /// <summary>
    ///     Glass stops a bullet and nothing else. A wall stops them all, and with nothing in the way, nothing stops any. A mob in
    ///         the way is not a barrier: it may be gone by the time the shot gets there, and a squadmate is shot past.
    /// </summary>
    [Test]
    public async Task TestWhatStopsAShot()
    {
        (string Gun, string? Barrier, bool Clear)[] shots =
        [
            (Rifle, Glass, false),
            (Laser, Glass, true),
            (Bolter, Glass, true),
            (Rifle, Wall, false),
            (Laser, Wall, false),
            (Bolter, Wall, false),
            (SolidBolter, Glass, false),
            (PassingBolter, Glass, true),
            (PassingBolter, Wall, false),
            (Rifle, Shooter, true),
            (Rifle, null, true),
        ];

        var (entManager, lanes) = await SetUpLanes(shots.Select(shot => (shot.Gun, shot.Barrier)).ToArray());

        await Pair.Server.WaitAssertion(() =>
        {
            var lineOfFireSystem = entManager.System<NpcLineOfFireSystem>();

            Assert.Multiple(() =>
            {
                for (var i = 0; i < shots.Length; i++)
                {
                    var (gun, barrier, clear) = shots[i];
                    Assert.That(lineOfFireSystem.HasLineOfFire(lanes[i].ShooterUid, lanes[i].TargetUid, 16f), Is.EqualTo(clear),
                        $"line of fire with {gun} past {barrier ?? "nothing"}");
                }
            });
        });
    }

    /// <summary>
    ///     Live: the check that decides whether it fires. One that can shoot through the glass is told so, and one that cannot
    ///         is told that it cannot.
    /// </summary>
    [TestCase(Rifle, false)]
    [TestCase(Laser, true)]
    public async Task TestRangedCombatGoesByTheGun(string gun, bool inLineOfFire)
    {
        var (entManager, shooterUid, targetUid) = await SetUp(gun, Glass);

        await Pair.Server.WaitPost(() =>
        {
            var rangedComponent = entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid);
            rangedComponent.Target = targetUid;
        });

        await Pair.RunTicksSync(LookTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var rangedComponent = entManager.GetComponent<NPCRangedCombatComponent>(shooterUid);
            Assert.That(rangedComponent.TargetInLOS, Is.EqualTo(inLineOfFire));
            Assert.That(rangedComponent.KsHasHadShot, Is.EqualTo(inLineOfFire));
        });
    }

    /// <summary>
    ///     A shot at one target is none at the next, which its gun cannot get to: not at once, while what it last saw was the
    ///         first one in its line of fire, nor once it has looked.
    /// </summary>
    [Test]
    public async Task TestAShotAtOneTargetIsNoneAtTheNext()
    {
        var (entManager, lanes) = await SetUpLanes((Rifle, null), (Rifle, Glass));
        var shooterUid = lanes[0].ShooterUid;

        await Pair.Server.WaitPost(() =>
            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = lanes[0].TargetUid);
        await Pair.RunTicksSync(LookTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var rangedComponent = entManager.GetComponent<NPCRangedCombatComponent>(shooterUid);
            Assert.That(rangedComponent.KsHasHadShot, "nothing is between it and the first");

            rangedComponent.Target = lanes[1].TargetUid;
            rangedComponent.LOSAccumulator = NPCCombatSystem.UnoccludedCooldown; // it has only just looked
            Assert.That(rangedComponent.KsHasHadShot, Is.False, "it has had no shot at the second");
        });

        await Pair.RunTicksSync(1);

        await Pair.Server.WaitAssertion(() =>
        {
            var rangedComponent = entManager.GetComponent<NPCRangedCombatComponent>(shooterUid);
            Assert.That(rangedComponent.TargetInLOS, "the test needs it yet to look at the second");
            Assert.That(rangedComponent.KsHasHadShot, Is.False, "what it saw was the first");
        });

        await Pair.RunTicksSync(LookTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var rangedComponent = entManager.GetComponent<NPCRangedCombatComponent>(shooterUid);
            Assert.That(rangedComponent.TargetInLOS, Is.False, "the glass stops its gun");
            Assert.That(rangedComponent.KsHasHadShot, Is.False);
        });
    }

    /// <summary>
    ///     Live, for every NPC on the shared gun tasks and not only operatives: sealed off behind glass that stops its gun,
    ///         there is no shot to wait for and nowhere to walk to get one. With a gun the glass does not stop, it fires.
    /// </summary>
    [TestCase(Rifle, false)]
    [TestCase(Laser, true)]
    public async Task TestOrdinaryNpcBehindGlass(string gun, bool shoots)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var handsSystem = entManager.System<SharedHandsSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid npcUid = default, gunUid = default;

        await server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;

            for (var y = -6; y <= 6; y++)
            {
                SpawnAt(entManager, Glass, gridUid, 2, y);
            }

            npcUid = SpawnAt(entManager, "KsLineOfFireTestWalker", gridUid, 0, 0);
            SpawnAt(entManager, NanoTrasenMob, gridUid, 4, 0);

            handsSystem.AddHand(npcUid, "right", HandLocation.Right);
            gunUid = SpawnAt(entManager, gun, gridUid, 0, 0);
            Assert.That(handsSystem.TryPickup(npcUid, gunUid, "right"), "the test needs it holding the gun");
        });

        await Pair.RunTicksSync(90);

        var ammoAtFirst = 0;

        await server.WaitPost(() =>
        {
            ammoAtFirst = GetAmmo(entManager, gunUid);

            var htnComponent = entManager.GetComponent<HTNComponent>(npcUid);
            htnComponent.Blackboard.SetValue("VisionRadius", 17.5f);
            htnComponent.Blackboard.SetValue("AggroVisionRadius", 25f);
            htnComponent.Blackboard.SetValue("RangedRange", 9f);
            htnComponent.RootTask = new HTNCompoundTask { Task = "KsLineOfFireTestCombat" };
            entManager.System<HTNSystem>().SetHTNEnabled((npcUid, htnComponent), true);
            entManager.System<NPCSystem>().WakeNPC(npcUid, htnComponent);
        });

        await Pair.RunTicksSync(90);

        await server.WaitAssertion(() =>
        {
            Assert.That(GetAmmo(entManager, gunUid) < ammoAtFirst, Is.EqualTo(shoots));

            if (!shoots)
                Assert.That(entManager.HasComponent<NPCRangedCombatComponent>(npcUid), Is.False, "it is waiting on a shot it cannot take");
        });
    }

    /// <summary>
    ///     A way to a shot ends somewhere with a shot. A hostile right behind the glass is as near to its far side as a clear
    ///         line got from further off, and walking up to the glass used to be planned as getting a shot at it. A turret, which
    ///         a path can end next to and not on, is reached all the same, in the open or round the end of the glass.
    /// </summary>
    [TestCase(Rifle, NanoTrasenMob, 0, false)]
    [TestCase(Laser, NanoTrasenMob, 0, true)]
    [TestCase(Rifle, Turret, 13, true)]
    [TestCase(Rifle, Turret, 1, true)]
    [TestCase(Rifle, Turret, 1, true, 1)] // near the glass, which ends a tile short: every path to within the clear distance fails
    [TestCase(Rifle, Turret, 0, false, 1)]
    [TestCase(Rifle, NanoTrasenMob, 0, false, -5, true)] // gone while the first path is being worked out: no second is asked for
    public async Task TestMovePlanEndsWithAShot(string gun, string hostile, int gap, bool valid, int npcX = -5, bool deleted = false)
    {
        const int glassX = 2;
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var handsSystem = entManager.System<SharedHandsSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, hostileUid = default;
        Task<(bool Valid, Dictionary<string, object>? Effects)> planTask = default!;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;

            for (var y = -6; y <= 6 - gap; y++)
            {
                SpawnAt(entManager, Glass, gridUid, glassX, y);
            }

            hostileUid = SpawnAt(entManager, hostile, gridUid, glassX + 1, 0);
        });

        await WaitForNavmeshSettled(Pair, gridUid);

        await server.WaitPost(() =>
        {
            var npcUid = SpawnAt(entManager, "KsLineOfFireTestWalker", gridUid, npcX, 0);
            handsSystem.AddHand(npcUid, "right", HandLocation.Right);
            Assert.That(handsSystem.TryPickup(npcUid, SpawnAt(entManager, gun, gridUid, npcX, 0), "right"), "the test needs it holding the gun");

            var moveToOperator = new MoveToOperator { RequireLosForRangeCheck = true, LineOfFire = true };
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(moveToOperator, oneOff: true);
            moveToOperator.Initialize(entManager.EntitySysManager);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, npcUid);
            blackboard.SetValue(moveToOperator.TargetKey, new EntityCoordinates(hostileUid, Vector2.Zero));
            blackboard.SetValue(moveToOperator.RangeKey, 7.5f); // short of the hostile, so that it has to walk
            planTask = moveToOperator.Plan(blackboard, default);

            if (deleted)
                entManager.DeleteEntity(npcUid);
        });

        for (var i = 0; i < 120 && !planTask.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That((await planTask).Valid, Is.EqualTo(valid));
    }

    private static int GetAmmo(IEntityManager entManager, EntityUid gunUid)
    {
        var ammoEvent = new GetAmmoCountEvent();
        entManager.EventBus.RaiseLocalEvent(gunUid, ref ammoEvent);
        return ammoEvent.Count;
    }

    /// <summary>
    ///     A shooter at 0,0 holding <paramref name="gun"/>, a hostile four tiles along, and maybe something in between.
    /// </summary>
    private async Task<(IEntityManager EntManager, EntityUid ShooterUid, EntityUid TargetUid)> SetUp(string gun, string? barrier = null)
    {
        var (entManager, lanes) = await SetUpLanes((gun, barrier));
        return (entManager, lanes[0].ShooterUid, lanes[0].TargetUid);
    }

    /// <summary>
    ///     One such shooter and hostile for each of <paramref name="lanes"/>, in rows a tile apart about the middle of the grid.
    /// </summary>
    private async Task<(IEntityManager EntManager, List<(EntityUid ShooterUid, EntityUid TargetUid)> Lanes)> SetUpLanes(params (string Gun, string? Barrier)[] lanes)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var handsSystem = entManager.System<SharedHandsSystem>();
        var map = await Pair.CreateTestMap();
        var spawned = new List<(EntityUid ShooterUid, EntityUid TargetUid)>();

        await server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;

            for (var i = 0; i < lanes.Length; i++)
            {
                var (gun, barrier) = lanes[i];
                var y = i - lanes.Length / 2;

                var shooterUid = SpawnAt(entManager, Shooter, gridUid, 0, y);
                var targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 4, y);

                if (barrier != null)
                    SpawnAt(entManager, barrier, gridUid, 2, y);

                handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
                var gunUid = SpawnAt(entManager, gun, gridUid, 0, y);
                Assert.That(handsSystem.TryPickup(shooterUid, gunUid, "right"), $"the test needs it holding {gun}");
                spawned.Add((shooterUid, targetUid));
            }
        });

        await Pair.RunTicksSync(2);

        return (entManager, spawned);
    }
}
