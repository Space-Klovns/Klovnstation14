#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.TargetShape;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;
using static Content.IntegrationTests.Tests._KS14.Vehicle.KsNpcVehicleTestPrototypes;

namespace Content.IntegrationTests.Tests._KS14.Vehicle;

/// <summary>
///     A vehicle is seen and shot by its whole hull, not its middle: a wall stub that hides only the middle, with both ends
///         of the hull in plain view, hides nothing, and the shot goes at a part of it a round gets to. Controls: the same
///         scene with no stub, and one with a wall hiding the whole hull.
/// </summary>
[TestOf(typeof(NpcTargetShapeSystem))]
public sealed class KsNpcVehicleShapeTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    // Only in this test's [TestPrototypes], so instance fields: the linter checks static ones only.
    private readonly EntProtoId _hull = "KsNpcVehicleShapeTestHull";
    private readonly EntProtoId _shooter = "KsNpcVehicleShapeTestShooter";
    private readonly EntProtoId _gun = "KsNpcVehicleShapeTestGun";
    private readonly EntProtoId _turret = "KsNpcVehicleShapeTestTurret";

    [TestPrototypes]
    private const string Prototypes = @"
# The test vehicle, hit by beams as a crew vehicle's hull is (Opaque), and hurt by them.
- type: entity
  parent: KsNpcVehicleTestVehicle
  id: KsNpcVehicleShapeTestHull
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: '-0.6,-1.2,0.6,1.2'
        density: 200
        mask:
        - MobMask
        layer:
        - MidImpassable
        - BulletImpassable
        - Opaque
  - type: Damageable
    damageContainer: StructuralInorganic
  - type: Injurable
    damageContainer: StructuralInorganic

# Shoots straight: no perception, so no dark aim.
- type: entity
  id: KsNpcVehicleShapeTestShooter
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        density: 185
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: MobState
  - type: Damageable
    damageContainer: Biological
  - type: NpcFactionMember
    factions:
    - Syndicate
  - type: Hands
  - type: CombatMode

- type: entity
  id: KsNpcVehicleShapeTestBeam
  components:
  - type: HitscanAmmo
  - type: HitscanBasicRaycast
  - type: HitscanBasicDamage
    damage:
      types:
        Piercing: 10

# A turret: its own gun, and it holds fire until a round would get there (KsHoldFireWhenBlocked), sight first.
- type: entity
  id: KsNpcVehicleShapeTestTurret
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        density: 185
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: NpcFactionMember
    factions:
    - Syndicate
  - type: CombatMode
  - type: Gun
    fireRate: 4
    minAngle: 0
    maxAngle: 0
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BasicEntityAmmoProvider
    proto: KsNpcVehicleShapeTestBeam
    capacity: 1000
    count: 1000

- type: entity
  id: KsNpcVehicleShapeTestGun
  components:
  - type: Item
    size: Small
  - type: Gun
    fireRate: 4
    minAngle: 0
    maxAngle: 0
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BasicEntityAmmoProvider
    proto: KsNpcVehicleShapeTestBeam
    capacity: 1000
    count: 1000
";

    public enum Cover
    {
        /// <summary>
        ///     One wall tile on the line to the hull's middle, with the hull's ends either side of it in view.
        /// </summary>
        MiddleHidden,

        /// <summary>
        ///     Control: nothing in the way.
        /// </summary>
        Open,

        /// <summary>
        ///     Control: a wall three tiles long, hiding the whole hull.
        /// </summary>
        AllHidden,
    }

    // The observer at (0.5, 0.5), the hull's middle at (6.5, 0.5), long side on: it reaches from y -0.7 to 1.7. A wall
    //      tile at x 4 to 5 hides its middle; the lines to its ends pass above and below that tile.
    private const int ObserverX = 0;
    private const int WallX = 4;
    private const int HullX = 6;

    private readonly record struct Scene(EntityUid GridUid, EntityUid ViewerUid, EntityUid HullUid);

    private async Task<Scene> SetUpScene(Cover cover, string viewerPrototype)
    {
        var map = await Pair.CreateTestMap();
        Scene scene = default;

        await Server.WaitPost(() =>
        {
            var gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-5, -5), new Vector2i(10, 5)).Owner;
            var viewerUid = SpawnAt(SEntMan, viewerPrototype, gridUid, ObserverX, 0);
            if (SEntMan.HasComponent<Content.Server.NPC.HTN.HTNComponent>(viewerUid))
                SEntMan.System<NPCSystem>().SleepNPC(viewerUid);

            var hullUid = SpawnAt(SEntMan, _hull, gridUid, HullX, 0);
            var driverUid = SEntMan.SpawnEntity(DriverNanoTrasen, MapCoordinates.Nullspace);
            Assert.That(SEntMan.System<VehicleSystem>().TrySetOperator((hullUid, SEntMan.GetComponent<VehicleComponent>(hullUid)), driverUid),
                Is.True, "precondition: driven by a hostile");

            switch (cover)
            {
                case Cover.MiddleHidden:
                    SpawnAt(SEntMan, TestWall, gridUid, WallX, 0);
                    break;
                case Cover.AllHidden:
                    for (var y = -1; y <= 1; y++)
                    {
                        SpawnAt(SEntMan, TestWall, gridUid, WallX, y);
                    }

                    break;
            }

            scene = new Scene(gridUid, viewerUid, hullUid);
        });

        await Pair.RunTicksSync(5);
        return scene;
    }

    private void AssertMiddleHidden(Scene scene, Cover cover)
    {
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        var middleInSight = SEntMan.System<NpcLineOfSightSystem>().InLineOfSight(transformSystem.GetMapCoordinates(scene.ViewerUid),
            transformSystem.GetMapCoordinates(scene.HullUid),
            range: 0f);
        Assert.That(middleInSight, Is.EqualTo(cover == Cover.Open), "precondition: the wall hides the hull's middle, or there is none");
    }

    [TestCase(Cover.MiddleHidden)]
    [TestCase(Cover.Open)]
    [TestCase(Cover.AllHidden)]
    public async Task TestSeenByAnyPartOfItsHull(Cover cover)
    {
        var scene = await SetUpScene(cover, LonerMob);

        await Server.WaitAssertion(() =>
        {
            AssertMiddleHidden(scene, cover);

            var perceptionSystem = SEntMan.System<NpcPerceptionSystem>();
            perceptionSystem.UpdateNow(scene.ViewerUid);
            Assert.That(perceptionSystem.IsVisible(scene.ViewerUid, scene.HullUid), Is.EqualTo(cover != Cover.AllHidden),
                cover == Cover.AllHidden ? "control: a wall hiding all of it hides it" : "its ends are in plain view");
        });
    }

    /// <summary>
    ///     An NPC shooting the hull has it in its line of fire, and hits it, round the stub: its rounds go at a part of the
    ///         hull they get to.
    /// </summary>
    [TestCase(Cover.MiddleHidden)]
    [TestCase(Cover.Open)]
    [TestCase(Cover.AllHidden)]
    public async Task TestShotAtAnyPartOfItsHull(Cover cover)
    {
        var scene = await SetUpScene(cover, _shooter);

        await Server.WaitPost(() =>
        {
            AssertMiddleHidden(scene, cover);

            var handsSystem = SEntMan.System<SharedHandsSystem>();
            handsSystem.AddHand(scene.ViewerUid, "right", HandLocation.Right);
            var gunUid = SEntMan.SpawnEntity(_gun, SEntMan.GetComponent<TransformComponent>(scene.ViewerUid).Coordinates);
            Assert.That(handsSystem.TryPickup(scene.ViewerUid, gunUid, "right"), "precondition: armed");

            Assert.That(SEntMan.System<NpcLineOfFireSystem>().HasLineOfFire(scene.ViewerUid, scene.HullUid, range: 10f),
                Is.EqualTo(cover != Cover.AllHidden),
                cover == Cover.AllHidden ? "control: nothing to shoot at past a wall hiding all of it" : "a round gets to its ends");

            SEntMan.EnsureComponent<NPCRangedCombatComponent>(scene.ViewerUid).Target = scene.HullUid;
        });

        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) (2f * tickRate));

        await Server.WaitAssertion(() =>
        {
            var rangedComponent = SEntMan.GetComponent<NPCRangedCombatComponent>(scene.ViewerUid);
            var damage = SEntMan.System<DamageableSystem>().GetTotalDamage(scene.HullUid);
            if (cover == Cover.AllHidden)
            {
                Assert.That(rangedComponent.TargetInLOS, Is.False, "control: a wall hiding all of it is in the way");
                Assert.That(damage, Is.EqualTo(FixedPoint2.Zero), "control: and nothing gets through it");
                return;
            }

            Assert.That(rangedComponent.TargetInLOS, Is.True, "in line of fire by its ends");
            Assert.That(damage, Is.GreaterThan(FixedPoint2.Zero), "and hit, at a part of it a round gets to, not into the stub");
        });
    }

    /// <summary>
    ///     A turret, which tells sight from a shot (<c>KsHoldFireWhenBlocked</c>), sees the hull by any part of it too, and
    ///         shoots it round the stub: its sight check went to the middle only, so a stub there hid a hull in plain view.
    /// </summary>
    [TestCase(Cover.MiddleHidden)]
    [TestCase(Cover.Open)]
    [TestCase(Cover.AllHidden)]
    public async Task TestTurretSeesAnyPartOfItsHull(Cover cover)
    {
        var scene = await SetUpScene(cover, _turret);

        await Server.WaitPost(() =>
        {
            AssertMiddleHidden(scene, cover);

            var rangedComponent = SEntMan.EnsureComponent<NPCRangedCombatComponent>(scene.ViewerUid);
            rangedComponent.KsHoldFireWhenBlocked = true;
            rangedComponent.Target = scene.HullUid;
        });

        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) (2f * tickRate));

        await Server.WaitAssertion(() =>
        {
            var rangedComponent = SEntMan.GetComponent<NPCRangedCombatComponent>(scene.ViewerUid);
            var damage = SEntMan.System<DamageableSystem>().GetTotalDamage(scene.HullUid);
            if (cover == Cover.AllHidden)
            {
                Assert.That(rangedComponent.TargetInLOS, Is.False, "control: a wall hiding all of it hides it from the turret");
                Assert.That(damage, Is.EqualTo(FixedPoint2.Zero), "control: and it holds fire");
                return;
            }

            Assert.That(rangedComponent.TargetInLOS, Is.True, "the turret sees it by its ends");
            Assert.That(damage, Is.GreaterThan(FixedPoint2.Zero), "and hits it, at a part of it a round gets to");
        });
    }
}
