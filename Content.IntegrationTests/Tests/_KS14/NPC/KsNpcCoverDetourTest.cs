#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.Access;
using Content.Shared.Access.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A walk that is only worth it while it is short (<see cref="MoveToOperator.KsMaxExtraWalk"/>), to cover say, when the
///         door on it does not open: it is given up rather than carried on by a far longer way, and the NPC picks another
///         spot, one it can get to.
/// </summary>
/// <remarks>
///     A wall runs up a grid at x = 2 with a door in it at y = 0, and perhaps a gap further up.
/// </remarks>
public sealed class KsNpcCoverDetourTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string WalkerMob = "KsCoverDetourTestMob";
    private const string CoverRoot = "KsCoverDetourTestRoot";
    private const string ThreatKey = "KsCoverDetourTestThreat";
    private const string WaitKey = "KsCoverDetourTestWait";

    private const int WallX = 2;
    private const int GridTop = 13;
    private const int NearGap = 2;

    /// <summary>
    ///     How near the door it gets before the door is bolted: too far to have opened it.
    /// </summary>
    private const float BoltDistance = 3f;

    private static readonly Vector2 Goal = new(4.5f, 0.5f);

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsCoverDetourTestMob
  components:
  - type: Hands
  - type: Access
    tags:
    - Security
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: NpcDoorUser
    maxDetourExtraDistance: 60 # further than any way round here: what stops it is the limit on the move
    blockedForgetAfter: 300s

# To the nearest spot, by the walk to it, out of the threat's sight, and to wait there. Not beside anything, so not in the
# doorway itself: bolted, that is no spot at all, however long a way round it may go.
- type: htnCompound
  id: KsCoverDetourTestRoot
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:TacticalPositionOperator
        key: KsCoverDetourTestSpot
        keyCoordinates: KsCoverDetourTestSpotCoordinates
        referenceCoordinatesKey: OwnerCoordinates
        maxRange: 40
        maxCandidates: 400
        avoidFireLanes: false
        distanceByWalk: true
        distanceCurve: !type:QuadraticCurve
          slope: -1
          exponent: 1
          yOffset: 1
        losReferenceCoordinatesKey: KsCoverDetourTestThreat
        losRadius: 40
        losCurve: !type:InverseBoolCurve
        wallCurve: !type:InverseBoolCurve
    - !type:HTNPrimitiveTask
      operator: !type:MoveToOperator
        targetKey: KsCoverDetourTestSpotCoordinates
        pathfindKey: KsCoverDetourTestPathfind
        rangeKey: KsCoverDetourTestRange
        ksMaxExtraWalk: 4
    - !type:HTNPrimitiveTask
      operator: !type:StaticWaitOperator
        key: KsCoverDetourTestWait
";

    public enum DoorTrouble
    {
        /// <summary>
        ///     Bolted while it is on its way.
        /// </summary>
        Bolted,

        /// <summary>
        ///     Looks as if it opens for it, and does not: its access was changed since it was built.
        /// </summary>
        Refuses,

        /// <summary>
        ///     Needs access it can see it has not got: it would sooner go round it than try it.
        /// </summary>
        Locked,
    }

    private sealed record Scene(IEntityManager EntManager, EntityUid GridUid, EntityUid DoorUid, EntityUid WalkerUid)
    {
        public Vector2 WalkerPosition => EntManager.GetComponent<TransformComponent>(WalkerUid).LocalPosition;
    }

    /// <param name="gapY">Where the gap in the wall is, if there is one.</param>
    private async Task<Scene> SetUp(DoorTrouble trouble, int? gapY, int startX, Vector2i[]? pillars = null)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, doorUid = default, walkerUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(startX - 9, -1), new Vector2i(7, GridTop)).Owner;

            for (var y = -1; y <= GridTop; y++)
            {
                if (y == 0)
                    doorUid = SpawnPoweredDoorAt(entManager, trouble == DoorTrouble.Bolted ? TestAirlock : TestSecurityAirlock, gridUid, WallX, y);
                else if (y != gapY)
                    SpawnAt(entManager, TestWall, gridUid, WallX, y);
            }

            foreach (var pillar in pillars ?? [])
                SpawnAt(entManager, TestWall, gridUid, pillar.X, pillar.Y);

            walkerUid = SpawnAt(entManager, WalkerMob, gridUid, startX, 0);
        });

        await Pair.RunTicksSync(90); // power and navmesh

        await server.WaitPost(() =>
        {
            entManager.GetComponent<HTNComponent>(walkerUid).Blackboard.SetValue(NPCBlackboard.NavInteract, true);

            if (trouble == DoorTrouble.Refuses)
            {
                var accessReaderSystem = entManager.System<AccessReaderSystem>();
                accessReaderSystem.GetMainAccessReader(doorUid, out var readerEntity);
                accessReaderSystem.TrySetAccesses(readerEntity!.Value, new List<ProtoId<AccessLevelPrototype>> { "Command" });
            }
            else if (trouble == DoorTrouble.Locked)
            {
                entManager.System<SharedAccessSystem>().TrySetTags(walkerUid, new List<ProtoId<AccessLevelPrototype>>());
            }
        });

        return new Scene(entManager, gridUid, doorUid, walkerUid);
    }

    /// <summary>
    ///     Runs until <paramref name="isDone"/>, or for <paramref name="maxTicks"/>. Returns whether it was.
    /// </summary>
    private async Task<bool> RunUntil(Func<bool> isDone, int maxTicks = 1200)
    {
        for (var i = 0; i < maxTicks; i++)
        {
            var done = false;
            await Pair.Server.WaitPost(() => done = isDone());
            if (done)
                return true;

            await Pair.RunTicksSync(1);
        }

        return false;
    }

    private async Task BoltOnceNear(Scene scene)
    {
        Assert.That(await RunUntil(() => scene.WalkerPosition.X > WallX - BoltDistance), "it never set out for the door");

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(scene.EntManager.GetComponent<DoorComponent>(scene.DoorUid).State, Is.EqualTo(DoorState.Closed), "it should not have opened it yet");
            Assert.That(scene.WalkerPosition.Y, Is.EqualTo(0.5f).Within(0.5f), "it should be going by the door");
            scene.EntManager.System<SharedDoorSystem>().SetBoltsDown((scene.DoorUid, scene.EntManager.GetComponent<DoorBoltComponent>(scene.DoorUid)), true);
        });
    }

    /// <summary>
    ///     Plans and starts one walk to <see cref="Goal"/>, or <paramref name="goal"/>, as its HTN would, and nothing after it.
    /// </summary>
    private async Task StartWalk(Scene scene, float? maxExtraWalk, Vector2? goal = null)
    {
        var moveOperator = new MoveToOperator { KsMaxExtraWalk = maxExtraWalk };
        var blackboard = scene.EntManager.GetComponent<HTNComponent>(scene.WalkerUid).Blackboard;
        Task<(bool Valid, Dictionary<string, object>? Effects)> planTask = default!;

        await Pair.Server.WaitPost(() =>
        {
            scene.EntManager.EntitySysManager.DependencyCollection.InjectDependencies(moveOperator, oneOff: true);
            moveOperator.Initialize(scene.EntManager.EntitySysManager);
            blackboard.SetValue(moveOperator.TargetKey, new EntityCoordinates(scene.GridUid, goal ?? Goal));
            planTask = moveOperator.Plan(blackboard, default);
        });

        Assert.That(await RunUntil(() => planTask.IsCompleted), "the walk was never planned");
        var (valid, effects) = await planTask;
        Assert.That(valid, "there should be a way there");
        Assert.That(effects, Contains.Key(moveOperator.PathfindKey), "it should be planned with a path");

        await Pair.Server.WaitPost(() =>
        {
            blackboard.SetValue(moveOperator.PathfindKey, effects![moveOperator.PathfindKey]);
            moveOperator.Startup(blackboard);
            scene.EntManager.System<NPCSystem>().WakeNPC(scene.WalkerUid);
        });
    }

    /// <summary>
    ///     With the door shut to it, a walk with a limit goes round by a gap two tiles off, and is given up where only the
    ///         one at the far end of the wall is left. With no limit it goes all the way round.
    /// </summary>
    /// <param name="startX">From far off, the walk planned is longer than the way round from the door is. What counts is how
    ///     much longer the walk gets, so that is no way either.</param>
    [TestCase(DoorTrouble.Bolted, GridTop, 4f, -3, false)]
    [TestCase(DoorTrouble.Bolted, GridTop, 4f, -26, false)]
    [TestCase(DoorTrouble.Bolted, GridTop, null, -3, true)]
    [TestCase(DoorTrouble.Bolted, NearGap, 4f, -3, true)]
    [TestCase(DoorTrouble.Locked, GridTop, 4f, -3, false)]
    [TestCase(DoorTrouble.Locked, GridTop, null, -3, true)]
    public async Task TestWalkIsGivenUpWhenOnlyAFarLongerWayIsLeft(DoorTrouble trouble, int gapY, float? maxExtraWalk, int startX, bool arrives)
    {
        var scene = await SetUp(trouble, gapY, startX);
        await StartWalk(scene, maxExtraWalk);

        if (trouble == DoorTrouble.Bolted)
            await BoltOnceNear(scene);

        var farthest = 0f;
        var status = SteeringStatus.Moving;
        var ended = await RunUntil(() =>
        {
            farthest = MathF.Max(farthest, scene.WalkerPosition.Y);
            status = scene.EntManager.GetComponent<NPCSteeringComponent>(scene.WalkerUid).Status;
            return status != SteeringStatus.Moving;
        });

        Assert.Multiple(() =>
        {
            Assert.That(ended, "the walk should have ended, one way or the other");

            if (arrives)
            {
                Assert.That(status, Is.EqualTo(SteeringStatus.InRange), "it should have gone round and got there");
                return;
            }

            Assert.That(farthest, Is.LessThan(4f), "it should not have gone off round the far end of the wall");
            Assert.That(status, Is.EqualTo(SteeringStatus.NoPath), "it should have given up the walk");
        });
    }

    /// <summary>
    ///     A walk that goes up one side of the wall and back down the other, as planned, is no longer for asking for the path
    ///         again on the way, however often. Half way up, where it is going is just across the wall, far nearer than either
    ///         corner of its path. And it asks past the middle of each tile, which the new path goes back to first. That
    ///         neither uses up the limit nor is over one with nothing left of it.
    /// </summary>
    [TestCase(4f)]
    [TestCase(0f)]
    public async Task TestAskingAgainForTheSameWayKeepsTheWalk(float maxExtraWalk)
    {
        var scene = await SetUp(DoorTrouble.Bolted, GridTop, startX: 0);

        await Pair.Server.WaitPost(() =>
        {
            scene.EntManager.System<SharedDoorSystem>().SetBoltsDown((scene.DoorUid, scene.EntManager.GetComponent<DoorBoltComponent>(scene.DoorUid)), true);
            scene.EntManager.System<NpcDoorSystem>().ReportBlocked(scene.WalkerUid, scene.DoorUid);
        });

        await StartWalk(scene, maxExtraWalk, goal: new Vector2(3.5f, 6.5f));

        for (var y = 1; y < GridTop; y++)
        {
            Assert.That(await RunUntil(() => scene.WalkerPosition.Y > y + 0.8f), $"it should be going up the wall; it is at {scene.WalkerPosition}");
            await Pair.Server.WaitPost(() => scene.EntManager.GetComponent<NPCSteeringComponent>(scene.WalkerUid).CurrentPath.Clear());
        }

        var status = SteeringStatus.Moving;
        await RunUntil(() => (status = scene.EntManager.GetComponent<NPCSteeringComponent>(scene.WalkerUid).Status) != SteeringStatus.Moving);
        Assert.That(status, Is.EqualTo(SteeringStatus.InRange), $"it should have got there; it is at {scene.WalkerPosition}");
    }

    /// <summary>
    ///     The nearest cover is just past the door, and there is more on its own side, further off. Once the door turns out
    ///         shut to it, it goes there: whether there is no other way past the wall, where it would otherwise stand at the
    ///         door picking the same spot over and over, or a far longer one, which it would otherwise go.
    /// </summary>
    [TestCase(DoorTrouble.Refuses, null)]
    [TestCase(DoorTrouble.Bolted, GridTop)]
    public async Task TestPicksCoverItCanGetToOnceTheDoorIsShut(DoorTrouble trouble, int? gapY)
    {
        // Out of the threat's sight: all of the far side of the wall but what it sees through a gap, and below the pillars.
        var scene = await SetUp(trouble, gapY, startX: -2, pillars: [new Vector2i(-10, 4), new Vector2i(-9, 4), new Vector2i(-8, 4)]);

        await Pair.Server.WaitPost(() =>
        {
            var htnComponent = scene.EntManager.GetComponent<HTNComponent>(scene.WalkerUid);
            htnComponent.Blackboard.SetValue("VisionRadius", 20f);
            htnComponent.Blackboard.SetValue(ThreatKey, new EntityCoordinates(scene.GridUid, new Vector2(0.5f, 12.5f)));
            htnComponent.Blackboard.SetValue("KsCoverDetourTestRange", 0.3f);
            htnComponent.Blackboard.SetValue(WaitKey, 600f);
            htnComponent.RootTask = new HTNCompoundTask { Task = CoverRoot };
            scene.EntManager.System<HTNSystem>().SetHTNEnabled((scene.WalkerUid, htnComponent), true);
            scene.EntManager.System<NPCSystem>().WakeNPC(scene.WalkerUid, htnComponent);
        });

        if (trouble == DoorTrouble.Bolted)
        {
            await BoltOnceNear(scene);
        }
        else
        {
            Assert.That(await RunUntil(() => scene.EntManager.System<NpcDoorSystem>().IsBlocked(scene.WalkerUid, scene.DoorUid)),
                $"it should have gone for the cover past the door, and been refused; it is at {scene.WalkerPosition}");
        }

        var farthest = 0f;
        var inCover = await RunUntil(() =>
        {
            farthest = MathF.Max(farthest, scene.WalkerPosition.Y);
            return scene.WalkerPosition is { X: < -7f, Y: < 4f };
        });

        Assert.That(inCover, $"it should have gone to the cover on its own side; it is at {scene.WalkerPosition}");
        Assert.That(farthest, Is.LessThan(4f), "without setting off round the wall first");
    }
}
