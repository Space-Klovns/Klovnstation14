#nullable enable
using System.Collections.Generic;
using System.Threading;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     <see cref="HTNSystem"/> runs every active NPC on every tick, however many there are and whether or not a new plan
///         is being worked out for it, and the planner does not give up its turn after a task that answers at once.
/// </summary>
public sealed class KsHtnEveryTickTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string TimerKey = "KsHtnEveryTickTimer";

    [TestPrototypes]
    private const string Prototypes = @"
- type: htnCompound
  id: KsHtnEveryTickRoot
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:WaitOperator
        key: KsHtnEveryTickTimer

- type: htnCompound
  id: KsHtnManyTasksRoot
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: entity
  id: KsHtnEveryTickMob
  components:
  - type: MobState
  - type: HTN
    enabled: false
    rootTask:
      task: KsHtnEveryTickRoot
";

    /// <summary>
    ///     Far more NPCs than used to fit in one tick's updates. Each one's task counts its time down by exactly the time
    ///         that passed, including across the replans it asks for every <see cref="HTNComponent.PlanCooldown"/>.
    /// </summary>
    [Test]
    public async Task TestEveryNpcRunsEveryTick()
    {
        const int count = 300;
        const int ticks = 30;
        const float start = 1000f;

        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var map = await Pair.CreateTestMap();
        var mobs = new List<(EntityUid Uid, HTNComponent Htn)>();
        var before = new float[count];

        await server.WaitPost(() =>
        {
            for (var i = 0; i < count; i++)
            {
                var mobUid = entManager.SpawnEntity("KsHtnEveryTickMob", map.GridCoords);
                var htnComponent = entManager.GetComponent<HTNComponent>(mobUid);
                htnComponent.Blackboard.SetValue(TimerKey, start);
                entManager.System<HTNSystem>().SetHTNEnabled((mobUid, htnComponent), true);
                entManager.System<NPCSystem>().WakeNPC(mobUid, htnComponent);
                mobs.Add((mobUid, htnComponent));
            }
        });

        // Long enough for every first plan to be worked out and taken up.
        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            for (var i = 0; i < count; i++)
            {
                Assert.That(mobs[i].Htn.Plan, Is.Not.Null, $"NPC {i} never got a plan");
                before[i] = mobs[i].Htn.Blackboard.GetValue<float>(TimerKey);
            }
        });

        await Pair.RunTicksSync(ticks);

        await server.WaitAssertion(() =>
        {
            var tickSeconds = (float)timing.TickPeriod.TotalSeconds;

            for (var i = 0; i < count; i++)
            {
                var passed = before[i] - mobs[i].Htn.Blackboard.GetValue<float>(TimerKey);
                Assert.That(passed, Is.EqualTo(ticks * tickSeconds).Within(tickSeconds / 2f),
                    $"NPC {i} was not run on every tick with the time that passed");
            }
        });
    }

    /// <summary>
    ///     A plan whose tasks all answer at once is worked out in one turn. Giving the turn up after each task made every
    ///         NPC's plan wait behind a slice of every other NPC's.
    /// </summary>
    [Test]
    public async Task TestPlanWithoutWaitingTasksTakesOneTurn()
    {
        var server = Pair.Server;
        var protoManager = server.ResolveDependency<IPrototypeManager>();

        await server.WaitAssertion(() =>
        {
            var job = new HTNPlanJob(
                10,
                protoManager,
                new HTNCompoundTask { Task = "KsHtnManyTasksRoot" },
                new NPCBlackboard(),
                null,
                CancellationToken.None);

            job.Run();

            Assert.That(job.Status, Is.EqualTo(JobStatus.Finished));
            Assert.That(job.Result!.Tasks, Has.Count.EqualTo(4));
        });
    }
}
