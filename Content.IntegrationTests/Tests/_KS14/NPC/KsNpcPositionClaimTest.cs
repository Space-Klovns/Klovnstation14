#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A spot <see cref="TacticalPositionOperator"/> picks is claimed by the NPC that goes there, for as long as it does,
///         and by nobody else.
/// </summary>
public sealed class KsNpcPositionClaimTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Walker = "KsPositionClaimTestWalker";
    private const string BackgroundWalker = "KsPositionClaimTestBackgroundWalker";
    private const string PostKey = "KsPositionClaimTestPost";
    private const float ExclusiveRadius = 3f;

    private static readonly Vector2i GridMin = new(-5, -5);
    private static readonly Vector2i GridMax = new(12, 5);
    private static readonly Vector2 Post = new(9.5f, 0.5f);

    /// <summary>
    ///     A walk to the free spot nearest the post: one that is the plan's last task, and one that outlives the plan.
    /// </summary>
    [TestPrototypes]
    private static readonly string Prototypes = Walk(Walker, "TaskFinished") + Walk(BackgroundWalker, "Never");

    private static string Walk(string id, string shutdownState)
    {
        return @$"
- type: htnCompound
  id: {id}Root
  branches:
  - preconditions:
    - !type:KeyExistsPrecondition
      key: {PostKey}
    tasks:
    - !type:HTNPrimitiveTask
      operator: !type:TacticalPositionOperator
        referenceCoordinatesKey: {PostKey}
        claimClearanceRadius: {ExclusiveRadius}
        exclusiveClaims: true
        distanceCurve: !type:QuadraticCurve
          slope: -0.5
          yOffset: 1
    - !type:HTNPrimitiveTask
      operator: !type:MoveToOperator
        targetKey: TacticalTargetCoordinates
        rangeKey: MovementRangeClose
        shutdownState: {shutdownState}

- type: entity
  parent: KsSquadTestMobSyndicate
  id: {id}
  components:
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: HTN
    enabled: false
    rootTask:
      task: {id}Root
";
    }

    /// <summary>
    ///     The claim holds from setting off until arriving, on the spot being walked to, whether the plan lasts that long or
    ///         not, and is gone after.
    /// </summary>
    [TestCase(Walker)]
    [TestCase(BackgroundWalker)]
    public async Task TestClaimLastsAsLongAsTheWalk(string prototype)
    {
        var (entManager, gridUid) = await SetUpGrid();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var walkerUid = await SpawnWalker(entManager, prototype, gridUid, 0, 0);

        await WaitUntilWalking(entManager, walkerUid);

        // This walk only: with the plan over at once, it would be followed by another.
        await Server.WaitPost(() => entManager.GetComponent<HTNComponent>(walkerUid).Blackboard.Remove<EntityCoordinates>(PostKey));

        for (var tick = 0; tick < 900; tick++)
        {
            var arrived = false;

            await Server.WaitAssertion(() =>
            {
                var claimed = claimSystem.TryGetClaim(walkerUid, out var claimCoordinates);
                arrived = !entManager.TryGetComponent<NPCSteeringComponent>(walkerUid, out var steeringComponent);

                if (arrived)
                {
                    Assert.That(claimed, Is.False, "the claim should be gone once there is nothing left of the plan or its walk");
                    return;
                }

                Assert.That(claimed, $"the claim was lost {tick} ticks into the walk");
                Assert.That(claimCoordinates, Is.EqualTo(steeringComponent!.Coordinates), "the claim should be of where it is going");
            });

            if (arrived)
                return;

            await Pair.RunTicksSync(1);
        }

        Assert.Fail("it never arrived");
    }

    /// <summary>
    ///     Two that plan side by side both pick the spot nearest the post. Only one gets it: the other goes no nearer to it
    ///         than the clearance radius.
    /// </summary>
    [Test]
    public async Task TestTwoPlanningTogetherDoNotShareASpot()
    {
        var (entManager, gridUid) = await SetUpGrid();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var firstUid = await SpawnWalker(entManager, Walker, gridUid, 0, -1);
        var secondUid = await SpawnWalker(entManager, Walker, gridUid, 0, 1);

        for (var tick = 0; tick < 300; tick++)
        {
            await Pair.RunTicksSync(1);
            var bothWalking = false;

            await Server.WaitAssertion(() =>
            {
                if (!entManager.TryGetComponent<NPCSteeringComponent>(firstUid, out var firstSteeringComponent) ||
                    !entManager.TryGetComponent<NPCSteeringComponent>(secondUid, out var secondSteeringComponent))
                    return;

                bothWalking = true;
                Assert.That(claimSystem.TryGetClaim(firstUid, out _) && claimSystem.TryGetClaim(secondUid, out _), "both should have claimed a spot");
                Assert.That((firstSteeringComponent.Coordinates.Position - secondSteeringComponent.Coordinates.Position).Length(),
                    Is.GreaterThanOrEqualTo(ExclusiveRadius),
                    "one of them should have been turned away from the other's spot");
            });

            if (bothWalking)
                return;
        }

        Assert.Fail("they never both set off");
    }

    /// <summary>
    ///     Most plans never run: working one out claims nothing. And a plan ending leaves a claim something else made alone.
    /// </summary>
    [Test]
    public async Task TestAPlanOnlyTouchesClaimsOfItsOwn()
    {
        var (entManager, gridUid) = await SetUpGrid();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var tacticalPositionOperator = new TacticalPositionOperator { ReferenceCoordinatesKey = PostKey };
        var blackboard = new NPCBlackboard();
        EntityUid npcUid = default;
        Task<(bool Valid, Dictionary<string, object>? Effects)>? planTask = null;

        await Server.WaitPost(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(tacticalPositionOperator, oneOff: true);
            npcUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            StageBlackboard(blackboard, gridUid);
            blackboard.SetValue(NPCBlackboard.Owner, npcUid);
            planTask = tacticalPositionOperator.Plan(blackboard, CancellationToken.None);
        });

        for (var tick = 0; tick < 300 && !planTask!.IsCompleted; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(planTask!.IsCompleted, "the plan never came back");
        Assert.That((await planTask).Valid, "the test needs a spot to be found");

        await Server.WaitAssertion(() =>
        {
            Assert.That(claimSystem.TryGetClaim(npcUid, out _), Is.False, "a plan that has not run should claim nothing");

            claimSystem.Claim(npcUid, new EntityCoordinates(gridUid, Post), TimeSpan.FromSeconds(10), ExclusiveRadius);
            tacticalPositionOperator.ConditionalShutdown(blackboard);
            Assert.That(claimSystem.TryGetClaim(npcUid, out _), "a plan that never got to its claim should not end another's");
        });
    }

    private async Task WaitUntilWalking(IEntityManager entManager, EntityUid walkerUid)
    {
        for (var tick = 0; tick < 300; tick++)
        {
            await Pair.RunTicksSync(1);
            var walking = false;
            await Server.WaitPost(() => walking = entManager.HasComponent<NPCSteeringComponent>(walkerUid));

            if (walking)
                return;
        }

        Assert.Fail("it never set off");
    }

    private async Task<EntityUid> SpawnWalker(IEntityManager entManager, string prototype, EntityUid gridUid, int x, int y)
    {
        EntityUid walkerUid = default;

        await Server.WaitPost(() =>
        {
            walkerUid = SpawnAt(entManager, prototype, gridUid, x, y);
            var htnComponent = entManager.GetComponent<HTNComponent>(walkerUid);
            StageBlackboard(htnComponent.Blackboard, gridUid);
            entManager.System<HTNSystem>().SetHTNEnabled((walkerUid, htnComponent), true);
            entManager.System<NPCSystem>().WakeNPC(walkerUid, htnComponent);
        });

        return walkerUid;
    }

    private static void StageBlackboard(NPCBlackboard blackboard, EntityUid gridUid)
    {
        blackboard.SetValue(PostKey, new EntityCoordinates(gridUid, Post));
        blackboard.SetValue("VisionRadius", 20f);
        blackboard.SetValue("AggroVisionRadius", 20f);
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpGrid()
    {
        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, GridMin, GridMax).Owner;
            GiveGravity(entManager, gridUid);
        });

        await WaitForNavmesh(Pair, gridUid, GridMin, GridMax);
        return (entManager, gridUid);
    }
}
