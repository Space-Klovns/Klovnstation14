#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.Meters;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Queries.Curves;
using Content.Server.NPC.Systems;
using NUnit.Framework;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.CPUJob.JobQueues.Queues;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A spot <see cref="TacticalPositionOperator"/> picks is claimed by the NPC that goes there, for as long as it does,
///         and by nobody else.
/// </summary>
public sealed class KsNpcPositionClaimTest : GameTest
{
    /// <summary>
    ///     Not the operator's default, which is in the private module.
    /// </summary>
    private static readonly QuadraticCurve NearestFirst = new() { Slope = -1f, Exponent = 1f, YOffset = 1f };

    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Walker = "KsPositionClaimTestWalker";
    private const string BackgroundWalker = "KsPositionClaimTestBackgroundWalker";
    private const string PatientWalker = "KsPositionClaimTestPatientWalker";
    private const string Stayer = "KsPositionClaimTestStayer";
    private const string StayKey = "KsPositionClaimTestStay";
    private const string PlansStartedMeter = "KsPositionClaimTestPlansStarted";
    private const string PostKey = "KsPositionClaimTestPost";
    private const float ExclusiveRadius = 3f;

    private static readonly Vector2i GridMin = new(-5, -5);
    private static readonly Vector2i GridMax = new(12, 5);
    private static readonly Vector2 Post = new(9.5f, 0.5f);

    /// <summary>
    ///     A walk to the free spot nearest the post, counting the plans that got to start: one that is the plan's last task,
    ///         one that outlives the plan, one with a stay after it, and one by an NPC that never replans unless it is
    ///         asked to. The claims run out long before the walk does.
    /// </summary>
    [TestPrototypes]
    private static readonly string Prototypes = @$"
- type: npcMeter
  id: {PlansStartedMeter}
  max: 100
  decayPerSecond: 0
" + Walk(Walker, "TaskFinished") + Walk(BackgroundWalker, "Never") + Walk(Stayer, "TaskFinished") + Walk(PatientWalker, "TaskFinished", planCooldown: 100000);

    private static string Walk(string id, string shutdownState, float planCooldown = 0.45f)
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
      operator: !type:AddMeterOperator
        meter: {PlansStartedMeter}
        amount: 1
    - !type:HTNPrimitiveTask
      operator: !type:TacticalPositionOperator
        referenceCoordinatesKey: {PostKey}
        claimClearanceRadius: {ExclusiveRadius}
        exclusiveClaims: true
        claimTtlBuffer: 0.1
        distanceCurve: !type:QuadraticCurve
          slope: -0.5
          yOffset: 1
    - !type:HTNPrimitiveTask
      operator: !type:MoveToOperator
        targetKey: TacticalTargetCoordinates
        rangeKey: MovementRangeClose
        shutdownState: {shutdownState}
    - !type:HTNPrimitiveTask
      operator: !type:WaitOperator
        key: {StayKey}

- type: entity
  parent: KsSquadTestMobSyndicate
  id: {id}
  components:
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: HTN
    enabled: false
    planCooldown: {planCooldown}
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
    ///     An NPC that stays at its spot has it for as long as it stays, long after the claim's own time is up, and no longer.
    /// </summary>
    [Test]
    public async Task TestClaimLastsAsLongAsTheStay()
    {
        var (entManager, gridUid) = await SetUpGrid();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var stayerUid = await SpawnWalker(entManager, Stayer, gridUid, 0, 0, stay: 100000f);

        await WaitUntilWalking(entManager, stayerUid);
        await WaitUntilArrived(entManager, stayerUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(entManager.GetComponent<NpcTacticalPositionClaimComponent>(stayerUid).ExpiresAt,
                Is.LessThan(Server.ResolveDependency<IGameTiming>().CurTime), "the test needs the claim's own time to be up");
            Assert.That(claimSystem.TryGetClaim(stayerUid, out _), "it is still there, so the spot should be its own");

            entManager.System<HTNSystem>().SetHTNEnabled((stayerUid, entManager.GetComponent<HTNComponent>(stayerUid)), false);
            Assert.That(claimSystem.TryGetClaim(stayerUid, out _), Is.False, "its plan is over, and the claim should be too");
        });
    }

    /// <summary>
    ///     One that falls asleep on its way, as the dead do, has no use for the spot.
    /// </summary>
    [Test]
    public async Task TestClaimEndsWhenTheWalkerFallsAsleep()
    {
        var (entManager, gridUid) = await SetUpGrid();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var walkerUid = await SpawnWalker(entManager, BackgroundWalker, gridUid, 0, 0);

        await WaitUntilWalking(entManager, walkerUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(claimSystem.TryGetClaim(walkerUid, out _), "it should have claimed the spot it is off to");
            entManager.System<NPCSystem>().SleepNPC(walkerUid);
            Assert.That(claimSystem.TryGetClaim(walkerUid, out _), Is.False, "it will never get there");
        });
    }

    /// <summary>
    ///     Two that plan side by side both pick the spot nearest the post. Only the first to run gets it.
    /// </summary>
    [Test]
    public async Task TestTwoPlanningTogetherDoNotShareASpot()
    {
        var (entManager, gridUid) = await SetUpGrid();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var tacticalPositionOperator = new TacticalPositionOperator
        {
            ReferenceCoordinatesKey = PostKey,
            ClaimClearanceRadius = ExclusiveRadius,
            ExclusiveClaims = true,
            DistanceCurve = NearestFirst,
        };

        var first = await PlanFor(entManager, tacticalPositionOperator, gridUid, 0, -1);
        var second = await PlanFor(entManager, tacticalPositionOperator, gridUid, 0, 1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(second.GetValue<EntityCoordinates>(tacticalPositionOperator.KeyCoordinates),
                Is.EqualTo(first.GetValue<EntityCoordinates>(tacticalPositionOperator.KeyCoordinates)), "the test needs both to pick the same spot");

            Assert.That(tacticalPositionOperator.Update(first, 0f), Is.EqualTo(HTNOperatorStatus.Finished), "the first should have the spot");
            Assert.That(tacticalPositionOperator.Update(second, 0f), Is.EqualTo(HTNOperatorStatus.Failed), "the second should be turned away");

            Assert.That(claimSystem.TryGetClaim(first.GetValue<EntityUid>(NPCBlackboard.Owner), out _), "the first should have claimed it");
            Assert.That(claimSystem.TryGetClaim(second.GetValue<EntityUid>(NPCBlackboard.Owner), out _), Is.False, "the second should have no claim");
        });
    }

    /// <summary>
    ///     An NPC whose spot is taken between planning and running works out another plan at once, rather than when its next
    ///         is due, and is off to a spot clear of the claim. A plan that has not started yet never does: nothing in it
    ///         runs twice.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TestLosingTheSpotReplansAtOnce(bool planRunning)
    {
        var (entManager, gridUid) = await SetUpGrid();
        var walkerUid = await SpawnWalker(entManager, PatientWalker, gridUid, 0, 0, planCooldown: 100000f);
        var planJob = await WorkOutPlan(entManager, walkerUid);
        EntityCoordinates lostCoordinates = default;

        await Server.WaitPost(() =>
        {
            lostCoordinates = (EntityCoordinates)planJob.Result!.Effects[1]!["TacticalTargetCoordinates"];
            entManager.System<NpcTacticalPositionClaimSystem>()
                .Claim(SpawnAt(entManager, SyndicateMob, gridUid, 0, 3), lostCoordinates, TimeSpan.FromMinutes(5), ExclusiveRadius);

            var htnComponent = entManager.GetComponent<HTNComponent>(walkerUid);
            if (planRunning)
                htnComponent.Plan = planJob.Result;
            else
                htnComponent.PlanningJob = planJob;
        });

        await WaitUntilWalking(entManager, walkerUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That((entManager.GetComponent<NPCSteeringComponent>(walkerUid).Coordinates.Position - lostCoordinates.Position).Length(),
                Is.GreaterThanOrEqualTo(ExclusiveRadius), "it should be off to a spot clear of the claim");

            // The first task of the one put in as already running is taken as started, so the only count is of the plan after it.
            Assert.That(entManager.System<NpcMeterSystem>().GetValue(walkerUid, PlansStartedMeter), Is.EqualTo(1f).Within(0.01f),
                "only the plan it carried out should have started");
        });
    }

    /// <summary>
    ///     Most plans never run: working one out claims nothing. And a plan ending leaves a claim something else made alone.
    /// </summary>
    [Test]
    public async Task TestAPlanOnlyTouchesClaimsOfItsOwn()
    {
        var (entManager, gridUid) = await SetUpGrid();
        var claimSystem = entManager.System<NpcTacticalPositionClaimSystem>();
        var tacticalPositionOperator = new TacticalPositionOperator { ReferenceCoordinatesKey = PostKey, DistanceCurve = NearestFirst };
        var blackboard = await PlanFor(entManager, tacticalPositionOperator, gridUid, 0, 0);
        var npcUid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);

        await Server.WaitAssertion(() =>
        {
            Assert.That(claimSystem.TryGetClaim(npcUid, out _), Is.False, "a plan that has not run should claim nothing");

            claimSystem.Claim(npcUid, new EntityCoordinates(gridUid, Post), TimeSpan.FromSeconds(10), ExclusiveRadius);
            tacticalPositionOperator.ConditionalShutdown(blackboard);
            Assert.That(claimSystem.TryGetClaim(npcUid, out _), "a plan that never got to its claim should not end another's");
        });
    }

    private async Task WaitUntilArrived(IEntityManager entManager, EntityUid walkerUid)
    {
        for (var tick = 0; tick < 900; tick++)
        {
            await Pair.RunTicksSync(1);
            var walking = true;
            await Server.WaitPost(() => walking = entManager.HasComponent<NPCSteeringComponent>(walkerUid));

            if (!walking)
                return;
        }

        Assert.Fail("it never arrived");
    }

    /// <summary>
    ///     Spawns an NPC and has <paramref name="tacticalPositionOperator"/> plan for it.
    /// </summary>
    /// <returns>Its blackboard, as it would be when the task starts.</returns>
    private async Task<NPCBlackboard> PlanFor(IEntityManager entManager, TacticalPositionOperator tacticalPositionOperator, EntityUid gridUid, int x, int y)
    {
        var blackboard = new NPCBlackboard();
        Task<(bool Valid, Dictionary<string, object>? Effects)>? planTask = null;

        await Server.WaitPost(() =>
        {
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(tacticalPositionOperator, oneOff: true);
            StageBlackboard(blackboard, gridUid);
            blackboard.SetValue(NPCBlackboard.Owner, SpawnAt(entManager, SyndicateMob, gridUid, x, y));
            planTask = tacticalPositionOperator.Plan(blackboard, CancellationToken.None);
        });

        for (var tick = 0; tick < 300 && !planTask!.IsCompleted; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(planTask!.IsCompleted, "the plan never came back");
        var (valid, effects) = await planTask;
        Assert.That(valid, "the test needs a spot to be found");

        await Server.WaitPost(() =>
        {
            foreach (var (key, value) in effects!)
            {
                blackboard.SetValue(key, value);
            }
        });

        return blackboard;
    }

    /// <summary>
    ///     Works out a plan for <paramref name="walkerUid"/>, as <see cref="HTNSystem"/> would, and does nothing with it.
    /// </summary>
    private async Task<HTNPlanJob> WorkOutPlan(IEntityManager entManager, EntityUid walkerUid)
    {
        var jobQueue = new JobQueue();
        HTNPlanJob? planJob = null;

        await Server.WaitPost(() =>
        {
            var htnComponent = entManager.GetComponent<HTNComponent>(walkerUid);
            planJob = new HTNPlanJob(1, Server.ResolveDependency<IPrototypeManager>(), htnComponent.RootTask, htnComponent.Blackboard.ShallowClone(), null);
            jobQueue.EnqueueJob(planJob);
        });

        for (var tick = 0; tick < 300 && planJob!.Status != JobStatus.Finished; tick++)
        {
            await Server.WaitPost(() => jobQueue.Process());
            await Pair.RunTicksSync(1);
        }

        Assert.That(planJob!.Result, Is.Not.Null, "the test needs a plan");
        return planJob;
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

    private async Task<EntityUid> SpawnWalker(IEntityManager entManager, string prototype, EntityUid gridUid, int x, int y, float planCooldown = 0f, float stay = 0f)
    {
        EntityUid walkerUid = default;

        await Server.WaitPost(() =>
        {
            walkerUid = SpawnAt(entManager, prototype, gridUid, x, y);
            var htnComponent = entManager.GetComponent<HTNComponent>(walkerUid);
            StageBlackboard(htnComponent.Blackboard, gridUid);
            htnComponent.Blackboard.SetValue(StayKey, stay);
            entManager.System<HTNSystem>().SetHTNEnabled((walkerUid, htnComponent), true, planCooldown: planCooldown);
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
