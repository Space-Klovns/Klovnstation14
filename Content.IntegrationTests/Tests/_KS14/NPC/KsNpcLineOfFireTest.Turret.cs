#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Queries.Considerations;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.Queries.Curves;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

public sealed partial class KsNpcLineOfFireTest
{
    [TestPrototypes]
    private const string TurretPrototypes = @"
# The rifle above fires bullets that stay at the shooter's feet, in the way of one that has to walk and shoot.
- type: entity
  id: KsLineOfFireTestFlyingCartridge
  components:
  - type: CartridgeAmmo
    proto: KsNpcTestBullet

- type: entity
  parent: KsLineOfFireTestRifle
  id: KsLineOfFireTestFlyingRifle
  components:
  - type: BallisticAmmoProvider
    proto: KsLineOfFireTestFlyingCartridge
    capacity: 100

# Solid to the pathfinder, as a mob is: one with no body is pathed onto a turret.
- type: entity
  parent: KsLineOfFireTestWalker
  id: KsLineOfFireTestSolidWalker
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

# Shot over and walked round. With the straight walk at a target clear, steering asks for no path.
- type: entity
  id: KsLineOfFireTestTurretTable
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: -0.45,-0.45,0.45,0.45
        layer:
        - TableLayer

# Walk to a shot at a target it has been given, and shoot. A turret is no mob, so no query picks it. The move is not left
#   to run in the background, where the range is only looked at once.
- type: htnCompound
  id: KsLineOfFireTestTurretCombat
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:MoveToOperator
        pathfindInPlanning: true
        removeKeyOnFinish: false
        targetKey: TargetCoordinates
        pathfindKey: TargetPathfind
        requireLosForRangeCheck: true
        lineOfFire: true
        rangeKey: RangedRange
    - !type:HTNPrimitiveTask
      operator: !type:GunOperator
        targetKey: Target

# The same, arriving as soon as steering has a shot.
- type: htnCompound
  id: KsLineOfFireTestTurretStopCombat
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:MoveToOperator
        pathfindInPlanning: true
        removeKeyOnFinish: false
        targetKey: TargetCoordinates
        pathfindKey: TargetPathfind
        stopOnLineOfSight: true
        requireLosForRangeCheck: true
        lineOfFire: true
        rangeKey: RangedRange
    - !type:HTNPrimitiveTask
      operator: !type:GunOperator
        targetKey: Target
";

    /// <summary>
    ///     A turret is solid and no mob, and is not in the way of a shot at itself: it is shot from the range asked for, not
    ///         walked up to. Nor does it give up on the way and start over: steering asked for a
    ///         path onto the turret instead of keeping the one it had planned.
    /// </summary>
    /// <param name="walledOff">Whether there is no way anywhere near the turret.</param>
    [Test]
    public async Task TestATurretIsShotFromRange(
        [Values("KsLineOfFireTestTurretCombat", "KsLineOfFireTestTurretStopCombat")] string compound,
        [Values] bool walledOff)
    {
        const float rangedRange = 6f;
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var handsSystem = entManager.System<SharedHandsSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, npcUid = default, gunUid = default, turretUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-7, -3), new Vector2i(5, 3)).Owner;
            GiveGravity(entManager, gridUid);
            turretUid = SpawnAt(entManager, Turret, gridUid, 4, 0);

            var tableReach = walledOff ? 3 : 0;
            for (var y = -tableReach; y <= tableReach; y++)
            {
                SpawnAt(entManager, "KsLineOfFireTestTurretTable", gridUid, 1, y);
            }
        });

        await WaitForNavmeshSettled(Pair, gridUid);

        var ammoAtFirst = 0;

        await server.WaitPost(() =>
        {
            npcUid = SpawnAt(entManager, "KsLineOfFireTestSolidWalker", gridUid, -6, 0);
            handsSystem.AddHand(npcUid, "right", HandLocation.Right);
            gunUid = SpawnAt(entManager, "KsLineOfFireTestFlyingRifle", gridUid, -6, 0);
            Assert.That(handsSystem.TryPickup(npcUid, gunUid, "right"), "the test needs it holding the gun");
            ammoAtFirst = GetAmmo(entManager, gunUid);

            var htnComponent = entManager.GetComponent<HTNComponent>(npcUid);
            htnComponent.Blackboard.SetValue("RangedRange", rangedRange);
            htnComponent.Blackboard.SetValue("Target", turretUid);
            htnComponent.Blackboard.SetValue("TargetCoordinates", new EntityCoordinates(turretUid, Vector2.Zero));
            htnComponent.RootTask = new HTNCompoundTask { Task = compound };
            entManager.System<HTNSystem>().SetHTNEnabled((npcUid, htnComponent), true);
            entManager.System<NPCSystem>().WakeNPC(npcUid, htnComponent);
        });

        var gaveUp = 0;

        // Long enough to walk right up to it, several times over. GunOperator takes its target off the blackboard when
        //      its plan ends, so it is given again.
        for (var i = 0; i < 240; i++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
            {
                if (entManager.TryGetComponent<NPCSteeringComponent>(npcUid, out var steeringComponent) && steeringComponent.Status == SteeringStatus.NoPath)
                    gaveUp++;

                var htnComponent = entManager.GetComponent<HTNComponent>(npcUid);
                htnComponent.Blackboard.SetValue("Target", turretUid);
                htnComponent.Blackboard.SetValue("TargetCoordinates", new EntityCoordinates(turretUid, Vector2.Zero));
            });
        }

        await server.WaitAssertion(() =>
        {
            var distance = (transformSystem.GetWorldPosition(turretUid) - transformSystem.GetWorldPosition(npcUid)).Length();

            Assert.Multiple(() =>
            {
                Assert.That(distance, Is.GreaterThan(rangedRange - 1f), "it walked up to the turret");
                Assert.That(GetAmmo(entManager, gunUid), Is.LessThan(ammoAtFirst), "it never shot");
                Assert.That(gaveUp, Is.Zero, "steering gave up on the way it had planned");
            });
        });
    }

    /// <summary>
    ///     Nor is a turret in the way of the spot it is believed to be at, which is on the floor and not on it.
    /// </summary>
    [Test]
    public async Task TestABelievedSpotOnATurretIsInTheLineOfFire()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, ownerUid = default, turretUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;
            // With a rifle in hand, so that it goes by what stops a bullet.
            ownerUid = SpawnAt(entManager, "KsLineOfFireTestWalker", gridUid, 0, 0);
            entManager.EnsureComponent<NpcPerceptionComponent>(ownerUid);
            var handsSystem = entManager.System<SharedHandsSystem>();
            handsSystem.AddHand(ownerUid, "right", HandLocation.Right);
            Assert.That(handsSystem.TryPickup(ownerUid, SpawnAt(entManager, Rifle, gridUid, 0, 0), "right"), "the test needs it holding the gun");
            turretUid = SpawnAt(entManager, Turret, gridUid, 4, 0);
        });

        await Pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var lineOfFire = new KsContactInLineOfFireCon { Radius = 8f, Curve = new BoolCurve() };
            lineOfFire.Initialise(entManager.EntitySysManager.DependencyCollection);

            var now = server.ResolveDependency<IGameTiming>().CurTime;
            entManager.System<NpcPerceptionSystem>().SetContact(ownerUid, turretUid, new NpcContact(NpcContactState.Lost, now, now, now,
                new EntityCoordinates(gridUid, new Vector2(4.5f, 0.5f)), default, null, Reacted: true));

            Assert.That(lineOfFire.GetScore(new NPCBlackboard(), ownerUid, turretUid), Is.EqualTo(1f));
        });
    }

    /// <summary>
    ///     A search for a firing spot on a turret, whose coordinates are the turret's own, finds one: the turret is solid,
    ///         and not in the way of a shot at itself.
    /// </summary>
    [Test]
    public async Task TestASpotIsFoundToShootATurretFrom()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, ownerUid = default, turretUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;
            ownerUid = SpawnAt(entManager, "KsLineOfFireTestWalker", gridUid, 0, 0);
            var handsSystem = entManager.System<SharedHandsSystem>();
            handsSystem.AddHand(ownerUid, "right", HandLocation.Right);
            Assert.That(handsSystem.TryPickup(ownerUid, SpawnAt(entManager, Rifle, gridUid, 0, 0), "right"), "the test needs it holding the gun");
            turretUid = SpawnAt(entManager, Turret, gridUid, 4, 0);
        });

        await WaitForNavmeshSettled(Pair, gridUid);

        var tacticalPositionOperator = new TacticalPositionOperator
        {
            ReferenceCoordinatesKey = "KsTestReference",
            MaxRange = 5f,
            // The default is a preset of the private module's.
            DistanceCurve = new BoolCurve(),
            AvoidFireLanes = false,
            LineOfFire = true,
            LosReferenceCoordinatesKey = "KsTestThreat",
            LosRadius = 10f,
            LosCurve = new BoolCurve(),
        };

        Task<(bool Valid, Dictionary<string, object>? Effects)> planTask = default!;

        await server.WaitPost(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(tacticalPositionOperator, oneOff: true);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, ownerUid);
            blackboard.SetValue("VisionRadius", 10f);
            blackboard.SetValue("KsTestReference", new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)));
            blackboard.SetValue("KsTestThreat", new EntityCoordinates(turretUid, Vector2.Zero));
            planTask = tacticalPositionOperator.Plan(blackboard, default);
        });

        for (var i = 0; i < 120 && !planTask.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(planTask.IsCompleted, "the position search never finished");
        var (valid, _) = await planTask;
        Assert.That(valid, "no spot was found with a shot at the turret");
    }
}
