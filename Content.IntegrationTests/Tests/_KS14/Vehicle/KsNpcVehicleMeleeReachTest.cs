#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Combat;
using Content.Server._KS14.NPC.TargetShape;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Vehicle;

/// <summary>
///     A melee NPC reaches a vehicle's hull and hits it. Every tile under a hull is a wall on the navmesh, so no path ends at
///         its middle, and a mob pressed against it is further from its middle than arm's reach: both the walk and the
///         reach go by the hull's nearest part. Controls: the same with a mob as the target, and the old measures, which
///         fail at the hull.
/// </summary>
[TestOf(typeof(NpcTargetShapeSystem))]
public sealed class KsNpcVehicleMeleeReachTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    // Only in this test's [TestPrototypes], so instance fields: the linter checks static ones only.
    private readonly EntProtoId _hull = "KsNpcVehicleMeleeReachTestHull";
    private readonly EntProtoId _attacker = "KsNpcVehicleMeleeReachTestAttacker";

    /// <summary>
    ///     The attacker's reach: less than from the hull's middle to anywhere a mob can stand beside it (1.35 + 0.35 at the
    ///         least), more than from its edge.
    /// </summary>
    private const float Reach = 1.2f;

    [TestPrototypes]
    private const string Prototypes = @"
# The test vehicle the size of a tank, hurt by blows.
- type: entity
  parent: KsNpcVehicleTestVehicle
  id: KsNpcVehicleMeleeReachTestHull
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: '-1.35,-1.9,1.35,1.9'
        density: 200
        mask:
        - MobMask
        layer:
        - MidImpassable
        - BulletImpassable
  - type: Damageable
    damageContainer: StructuralInorganic
  - type: Injurable
    damageContainer: StructuralInorganic

# Walks, and hits with its own fists, at a reach of 1.2.
- type: entity
  id: KsNpcVehicleMeleeReachTestAttacker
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
  - type: HTN
    enabled: false
    rootTask:
      task: IdleCompound
  - type: NpcFactionMember
    factions:
    - Syndicate
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: CombatMode
  - type: MeleeWeapon
    range: 1.2
    attackRate: 2
    damage:
      types:
        Blunt: 10
";

    /// <summary>
    ///     Long enough for a new navmesh chunk.
    /// </summary>
    private const int NavmeshTicks = 90;

    // The hull's middle at (4.5, 0.5), long side along y: it reaches from x 3.15 to 5.85 and y -1.4 to 2.4. The attacker
    //      starts past its top end, so the nearest spot beside it is off that end, 2.4 from its middle.
    private const int HullX = 4;
    private const int AttackerX = 4;
    private const int AttackerY = 6;

    private readonly record struct Scene(EntityUid GridUid, EntityUid AttackerUid, EntityUid HullUid);

    /// <summary>
    ///     A wall across the way from the attacker to the hull, from x 1 to 7 at y 4, so that it walks round it by a path,
    ///         rather than straight at the hull.
    /// </summary>
    private const int WallY = 4;

    private async Task<Scene> SetUpScene(bool wall = false)
    {
        var map = await Pair.CreateTestMap();
        Scene scene = default;

        await Server.WaitPost(() =>
        {
            var gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-3, -7), new Vector2i(11, 10)).Owner;
            var attackerUid = SpawnAt(SEntMan, _attacker, gridUid, AttackerX, AttackerY);
            var hullUid = SpawnAt(SEntMan, _hull, gridUid, HullX, 0);
            for (var x = 1; wall && x <= 7; x++)
            {
                SpawnAt(SEntMan, TestWall, gridUid, x, WallY);
            }

            scene = new Scene(gridUid, attackerUid, hullUid);
        });

        await Pair.RunTicksSync(NavmeshTicks);
        return scene;
    }

    /// <summary>
    ///     Mechanism: a melee NPC set on the hull walks round a wall to beside it, off its end, and hits it there.
    /// </summary>
    [Test]
    public async Task TestMeleeNpcWalksUpAndHitsAHull()
    {
        var scene = await SetUpScene(wall: true);

        await Server.WaitPost(() =>
        {
            SEntMan.EnsureComponent<NPCMeleeCombatComponent>(scene.AttackerUid).Target = scene.HullUid;
            SEntMan.System<NPCSystem>().WakeNPC(scene.AttackerUid, SEntMan.GetComponent<HTNComponent>(scene.AttackerUid));
        });

        var damageableSystem = SEntMan.System<DamageableSystem>();
        var tickRate = (int) Server.ResolveDependency<IGameTiming>().TickRate;
        var damage = FixedPoint2.Zero;
        var unreachable = false;
        for (var tick = 0; tick < 15 * tickRate && damage == FixedPoint2.Zero; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                damage = damageableSystem.GetTotalDamage(scene.HullUid);
                // MeleeOperator fails its task on this: a real NPC gives up there
                unreachable |= SEntMan.GetComponent<NPCMeleeCombatComponent>(scene.AttackerUid).Status == CombatStatus.TargetUnreachable;
            });
        }

        await Server.WaitAssertion(() =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var attackerPosition = transformSystem.GetWorldPosition(scene.AttackerUid);
            var middleDistance = (attackerPosition - transformSystem.GetWorldPosition(scene.HullUid)).Length();
            var edgeDistance = SEntMan.System<NpcTargetShapeSystem>().GetDistance(scene.HullUid, attackerPosition);
            Assert.That(damage, Is.GreaterThan(FixedPoint2.Zero),
                $"it should get to the hull and hit it; it is {edgeDistance:F2} from its edge, {middleDistance:F2} from its middle, " +
                $"status {SEntMan.GetComponent<NPCMeleeCombatComponent>(scene.AttackerUid).Status}");
            Assert.That(middleDistance, Is.GreaterThan(Reach), "precondition: hit from where its middle is out of reach");
            Assert.That(unreachable, Is.False, "and on the way, never found it out of reach of any path, which ends the attack");
        });
    }

    /// <summary>
    ///     The operative melee branch's own pieces: walking to where <see cref="KsMeleeApproachOperator"/> says plans a path,
    ///         and arriving there leaves the hull in reach by <see cref="KsTargetInReachPrecondition"/>. Walking to the hull's
    ///         middle plans none, and upstream's <see cref="TargetInRangePrecondition"/> never has it in reach from there.
    /// </summary>
    [Test]
    public async Task TestMeleeBranchPlansToAHull()
    {
        var scene = await SetUpScene();
        const string targetKey = "Target";
        const string targetCoordinatesKey = "TargetCoordinates";
        const string approachKey = "MeleeApproachCoordinates";
        const string meleeRangeKey = "MeleeRange";

        NPCBlackboard blackboard = default!;
        System.Threading.Tasks.Task<(bool Valid, Dictionary<string, object>? Effects)> approachTask = default!;
        System.Threading.Tasks.Task<(bool Valid, Dictionary<string, object>? Effects)> approachPlanTask = default!;
        System.Threading.Tasks.Task<(bool Valid, Dictionary<string, object>? Effects)> middlePlanTask = default!;

        await Server.WaitPost(() =>
        {
            blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, scene.AttackerUid);
            blackboard.SetValue(meleeRangeKey, 1f);
            blackboard.SetValue(targetKey, scene.HullUid);
            blackboard.SetValue(targetCoordinatesKey, new EntityCoordinates(scene.HullUid, Vector2.Zero));

            var approachOperator = new KsMeleeApproachOperator
            {
                TargetKey = targetKey,
                OriginKey = targetCoordinatesKey,
                CoordinatesKey = approachKey,
            };
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(approachOperator, oneOff: true);
            approachOperator.Initialize(SEntMan.EntitySysManager);
            approachTask = approachOperator.Plan(blackboard, CancellationToken.None);
        });

        var (approachValid, approachEffects) = await approachTask;
        Assert.That(approachValid, "precondition: the approach plans");
        var approachCoordinates = (EntityCoordinates) approachEffects![approachKey];
        Assert.That(approachCoordinates.EntityId, Is.EqualTo(scene.HullUid), "a spot that follows the hull");
        Assert.That(approachCoordinates.Position, Is.Not.EqualTo(Vector2.Zero), "beside it, not its middle");

        await Server.WaitPost(() =>
        {
            blackboard.SetValue(approachKey, approachCoordinates);

            var moveToOperator = new MoveToOperator { TargetKey = approachKey, RangeKey = meleeRangeKey };
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(moveToOperator, oneOff: true);
            moveToOperator.Initialize(SEntMan.EntitySysManager);
            approachPlanTask = moveToOperator.Plan(blackboard, CancellationToken.None);

            var middleMoveToOperator = new MoveToOperator { TargetKey = targetCoordinatesKey, RangeKey = meleeRangeKey };
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(middleMoveToOperator, oneOff: true);
            middleMoveToOperator.Initialize(SEntMan.EntitySysManager);
            middlePlanTask = middleMoveToOperator.Plan(blackboard, CancellationToken.None);
        });

        for (var i = 0; i < 300 && !(approachPlanTask.IsCompleted && middlePlanTask.IsCompleted); i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(middlePlanTask.IsCompleted && approachPlanTask.IsCompleted, "precondition: both paths searched for");
        var (middleValid, _) = await middlePlanTask;
        var (valid, effects) = await approachPlanTask;
        Assert.That(middleValid, Is.False, "control: no path ends under the hull");
        Assert.That(valid, "a path ends beside the hull");

        await Server.WaitAssertion(() =>
        {
            // As the planner does, the owner is where the move leaves it.
            blackboard.SetValue(NPCBlackboard.OwnerCoordinates, (EntityCoordinates) effects![NPCBlackboard.OwnerCoordinates]);

            var inReach = new KsTargetInReachPrecondition { TargetKey = targetKey, RangeKey = meleeRangeKey };
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(inReach, oneOff: true);
            inReach.Initialize(SEntMan.EntitySysManager);
            Assert.That(inReach.IsMet(blackboard), "the hull is in reach from beside it");

            var inRange = new TargetInRangePrecondition { TargetKey = targetKey, RangeKey = meleeRangeKey };
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(inRange, oneOff: true);
            inRange.Initialize(SEntMan.EntitySysManager);
            Assert.That(inRange.IsMet(blackboard), Is.False, "control: measured to its middle, it is not");
        });
    }
}
