#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     The cooldowns of the solo search for cover (<see cref="KsNpcSoloSystem.RecordAttempt"/>) and of the break-off's search
///         (<see cref="KsNpcSurviveSystem.StartCoverSearchBackoff"/>) are recorded when their plan starts, not while planning:
///         the planner works out a plan on every replan and throws away the ones that lose to the running plan.
/// </summary>
public sealed class KsNpcFairnessReplanTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string BusyKey = "KsFairnessReplanTestBusy";
    private readonly string _mob = "KsFairnessReplanTestMob";

    /// <summary>
    ///     Branch 0 is a long wait that bars itself for its length. Branch 1 records both searches, and so is planned on every
    ///         replan while the wait runs, and loses to it (HTNSystem: a record lower at no index does not replace).
    /// </summary>
    [TestPrototypes]
    private const string Prototypes = @"
- type: htnCompound
  id: KsFairnessReplanTestRoot
  branches:
  - preconditions:
    - !type:KeyTimePassedPrecondition
      key: KsFairnessReplanTestBusy
    tasks:
    - !type:HTNPrimitiveTask
      operator: !type:SetTimeOperator
        key: KsFairnessReplanTestBusy
        offset: 1000
    - !type:HTNPrimitiveTask
      operator: !type:SetFloatOperator
        targetKey: KsFairnessReplanTestWait
        amount: 1000
    - !type:HTNPrimitiveTask
      operator: !type:WaitOperator
        key: KsFairnessReplanTestWait
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:RecordSoloAttemptOperator
        action: Cover
    - !type:HTNPrimitiveTask
      operator: !type:BackOffCoverSearchOperator
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: entity
  id: KsFairnessReplanTestMob
  components:
  - type: MobState
  - type: HTN
    enabled: false
    planCooldown: 0
    rootTask:
      task: KsFairnessReplanTestRoot
  - type: KsNpcFairness
    solo: {}
    survive: {}
";

    /// <summary>
    ///     While the wait runs, every replan works out the searches' branch and drops it: neither cooldown is set. The control
    ///         mob, barred from the wait, runs that branch, and both are.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TestLosingReplanDoesNotRecordTheSearches(bool waitBarred)
    {
        var entManager = Server.EntMan;
        var timing = Server.ResolveDependency<IGameTiming>();
        var map = await Pair.CreateTestMap();
        EntityUid mobUid = default;

        await Server.WaitPost(() =>
        {
            mobUid = entManager.SpawnEntity(_mob, map.GridCoords);
            var htnComponent = entManager.GetComponent<HTNComponent>(mobUid);
            if (waitBarred)
                htnComponent.Blackboard.SetValue(BusyKey, timing.CurTime + TimeSpan.FromSeconds(1000));

            entManager.System<HTNSystem>().SetHTNEnabled((mobUid, htnComponent), true);
            entManager.System<NPCSystem>().WakeNPC(mobUid, htnComponent);
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            var fairnessComponent = entManager.GetComponent<KsNpcFairnessComponent>(mobUid);
            if (waitBarred)
            {
                Assert.That(fairnessComponent.SoloCoverReadyAt, Is.GreaterThan(TimeSpan.Zero), "the searches' plan ran");
                Assert.That(fairnessComponent.BreakOffSearchReadyAt, Is.GreaterThan(TimeSpan.Zero), "the searches' plan ran");
                return;
            }

            Assert.That(entManager.GetComponent<HTNComponent>(mobUid).Plan?.BranchTraversalRecord, Is.EqualTo(new[] { 0 }),
                "the wait should still be running");
            Assert.That(fairnessComponent.SoloCoverReadyAt, Is.EqualTo(TimeSpan.Zero),
                "a replan that lost to the running plan recorded the solo search");
            Assert.That(fairnessComponent.BreakOffSearchReadyAt, Is.EqualTo(TimeSpan.Zero),
                "a replan that lost to the running plan backed off the break-off search");
        });
    }
}
