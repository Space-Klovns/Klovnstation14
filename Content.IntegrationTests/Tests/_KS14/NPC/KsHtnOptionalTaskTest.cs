#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The planner's <c>optional</c> knob: an optional task that cannot plan is skipped and its branch carries
///         on, while the same task without the knob still fails the branch and falls through to the next one. Also how it
///         backtracks through nested compounds.
/// </summary>
public sealed class KsHtnOptionalTaskTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestPrototypes]
    private const string Prototypes = @"
- type: htnCompound
  id: KsOptionalTestPrimitiveRoot
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      optional: true
      preconditions:
      - !type:KeyExistsPrecondition
        key: KsOptionalTestMissingKey
      operator: !type:NoOperator
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: htnCompound
  id: KsOptionalTestRequiredRoot
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      preconditions:
      - !type:KeyExistsPrecondition
        key: KsOptionalTestMissingKey
      operator: !type:NoOperator
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: htnCompound
  id: KsOptionalTestCompoundRoot
  branches:
  - tasks:
    - !type:HTNCompoundTask
      optional: true
      task: KsOptionalTestUnplannable
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: htnCompound
  id: KsOptionalTestUnplannable
  branches:
  - preconditions:
    - !type:KeyExistsPrecondition
      key: KsOptionalTestMissingKey
    tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: htnCompound
  id: KsBacktrackTestRoot
  branches:
  - tasks:
    - !type:HTNCompoundTask
      task: KsBacktrackTestNested
    - !type:HTNPrimitiveTask # only plans after the nested compound's second branch
      preconditions:
      - !type:KeyExistsPrecondition
        key: KsBacktrackTestSecondBranch
      operator: !type:NoOperator
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: htnCompound
  id: KsBacktrackTestNested
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:SetTimeOperator
        key: KsBacktrackTestSecondBranch

- type: htnCompound
  id: KsBacktrackTestNothingWorksRoot
  branches:
  - tasks:
    - !type:HTNCompoundTask
      task: KsBacktrackTestNested
    - !type:HTNPrimitiveTask # never plans, whichever branch the nested compound took
      preconditions:
      - !type:KeyExistsPrecondition
        key: KsOptionalTestMissingKey
      operator: !type:NoOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
";

    /// <summary>
    ///     What the planner makes of a branch with a task in it that cannot plan: which branches it took, and how many tasks
    ///         the plan has.
    /// </summary>
    [Test]
    public async Task TestBranchWithATaskThatCannotPlan()
    {
        // The planner used to lose what comes after the compound, and hand back a plan cut short at its end.
        await AssertPlan("KsBacktrackTestRoot", [0, 1], 3,
            "the nested compound's second branch should let the rest of the root's first branch plan, both tasks after it included");
        await AssertPlan("KsBacktrackTestNothingWorksRoot", [1], 1,
            "with no branch of the nested compound any use, the branch it is in should fail as a whole");
        await AssertPlan("KsOptionalTestPrimitiveRoot", [0], 1,
            "an optional primitive should be skipped, and neither fail its branch nor be in the plan");
        await AssertPlan("KsOptionalTestRequiredRoot", [1], 1,
            "without optional, a primitive that cannot plan should fail its branch");
        await AssertPlan("KsOptionalTestCompoundRoot", [0], 1,
            "an optional compound should be skipped, and neither fail its branch nor add a traversal entry");
    }

    private async Task AssertPlan(string rootCompound, List<int> expectedRecord, int expectedTasks, string message)
    {
        var plan = await PlanFor(rootCompound);

        Assert.That(plan, Is.Not.Null, $"{rootCompound} should plan: {message}");
        Assert.Multiple(() =>
        {
            Assert.That(plan!.BranchTraversalRecord, Is.EqualTo(expectedRecord), $"{rootCompound}, branches taken: {message}");
            Assert.That(plan.Tasks, Has.Count.EqualTo(expectedTasks), $"{rootCompound}, tasks planned: {message}");
        });
    }

    private async Task<HTNPlan?> PlanFor(string rootCompound)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var protoManager = server.ResolveDependency<IPrototypeManager>();

        HTNPlan? plan = null;

        await server.WaitAssertion(() =>
        {
            var ownerUid = entManager.SpawnEntity(null, MapCoordinates.Nullspace);
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, ownerUid);

            var job = new HTNPlanJob(
                maxTime: 10,
                protoManager,
                new HTNCompoundTask { Task = rootCompound },
                blackboard,
                branchTraversal: null);

            // The job suspends once on start and again after every primitive it plans, so keep resuming it.
            for (var i = 0; i < 100 && job.Status != JobStatus.Finished; i++)
            {
                job.Run();
            }

            Assert.That(job.Status, Is.EqualTo(JobStatus.Finished), $"{rootCompound} should finish planning");
            Assert.That(job.Exception, Is.Null, $"{rootCompound} should plan without an exception");
            plan = job.Result;

            entManager.DeleteEntity(ownerUid);
        });

        return plan;
    }
}
