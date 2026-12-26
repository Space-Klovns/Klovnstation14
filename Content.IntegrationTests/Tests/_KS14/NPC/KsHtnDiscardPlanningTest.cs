#nullable enable
using System.Collections.Generic;
using System.Threading;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.Meters;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Systems;
using Content.Server.RatKing;
using Content.Shared.RatKing;
using Robust.Shared.GameObjects;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>Succeeds at planning with the value as it is then, and stores it again when it starts.</summary>
public sealed partial class KsHtnTestCopyValueOperator : HTNOperator
{
    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var effects = new Dictionary<string, object> { { "KsTestValue", blackboard.GetValue<int>("KsTestValue") } };
        return Task.FromResult<(bool, Dictionary<string, object>?)>((true, effects));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
        => HTNOperatorStatus.Continuing;
}

/// <summary>Waits to be told to go, then changes the value and is done.</summary>
public sealed partial class KsHtnTestChangeValueOperator : HTNOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.ContainsKey("KsTestGo"))
            return HTNOperatorStatus.Continuing;

        blackboard.SetValue("KsTestValue", 2);
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>
///     A plan asked for before something changed is not taken up after it: when the NPC is put to sleep or ordered to do
///         something else, or when the running plan moves on a task.
/// </summary>
public sealed class KsHtnDiscardPlanningTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Meter = "KsHtnDiscardTestMeter";
    private const string Marker = "KsHtnDiscardTestMarker";

    [TestPrototypes]
    private const string Prototypes = @"
- type: npcMeter
  id: KsHtnDiscardTestMeter
  max: 100
  decayPerSecond: 0

- type: htnCompound
  id: KsHtnDiscardTestRoot
  branches:
  - preconditions:
    - !type:HasVirtualMarkerPrecondition
      id: KsHtnDiscardTestMarker
    tasks:
    - !type:HTNPrimitiveTask
      operator: !type:AddMeterOperator
        meter: KsHtnDiscardTestMeter
        amount: 1
    - !type:HTNPrimitiveTask
      operator: !type:WaitOperator
        key: KsHtnDiscardTimer
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:WaitOperator
        key: KsHtnDiscardTimer

- type: htnCompound
  id: KsHtnDiscardTaskRoot
  branches:
  - preconditions:
    - !type:HasVirtualMarkerPrecondition
      id: KsHtnDiscardTestMarker
    tasks:
    - !type:HTNPrimitiveTask
      operator: !type:KsHtnTestCopyValueOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:KsHtnTestChangeValueOperator
    - !type:HTNPrimitiveTask
      operator: !type:WaitOperator
        key: KsHtnDiscardTimer

- type: entity
  id: KsHtnDiscardTestMob
  components:
  - type: MobState
  - type: HTN
    enabled: false
    planCooldown: 0
    rootTask:
      task: KsHtnDiscardTestRoot

- type: entity
  id: KsHtnDiscardTaskMob
  components:
  - type: MobState
  - type: HTN
    enabled: false
    planCooldown: 0
    rootTask:
      task: KsHtnDiscardTaskRoot
";

    private async Task<(EntityUid Uid, HTNComponent Htn)> SpawnNpc(string prototype, bool marked)
    {
        var map = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        HTNComponent htnComponent = default!;

        await Server.WaitPost(() =>
        {
            mobUid = Server.EntMan.SpawnEntity(prototype, map.GridCoords);
            htnComponent = Server.EntMan.GetComponent<HTNComponent>(mobUid);
            htnComponent.Blackboard.SetValue(EnsureVirtualMarkerOperator.MarkerSet,
                marked ? new HashSet<string> { Marker } : new HashSet<string>());
            htnComponent.Blackboard.SetValue("KsHtnDiscardTimer", 1000f);
            htnComponent.Blackboard.SetValue("KsTestValue", 1);
            Server.EntMan.System<HTNSystem>().SetHTNEnabled((mobUid, htnComponent), true);
            Server.EntMan.System<NPCSystem>().WakeNPC(mobUid, htnComponent);
        });

        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(htnComponent.Plan, Is.Not.Null, "control: the NPC has no plan");
            Assert.That(htnComponent.Planning, "control: no replan is in flight");
        });

        return (mobUid, htnComponent);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TestPlanAskedForBeforeAnInterruptionIsNotRun(bool ratKingOrder)
    {
        var (mobUid, htnComponent) = await SpawnNpc("KsHtnDiscardTestMob", marked: true);

        await Server.WaitPost(() =>
        {
            var npcSystem = Server.EntMan.System<NPCSystem>();

            if (ratKingOrder)
                Server.EntMan.System<RatKingSystem>().UpdateServantNpc(mobUid, RatKingOrderType.Stay);
            else
                npcSystem.SleepNPC(mobUid);

            htnComponent.Blackboard.SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string>());
            npcSystem.WakeNPC(mobUid, htnComponent);
        });

        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
            Assert.That(Server.EntMan.System<NpcMeterSystem>().GetValue(mobUid, Meter), Is.EqualTo(1f).Within(0.01f),
                "the marked branch ran again, from a plan asked for while the marker was still there"));
    }

    [Test]
    public async Task TestPlanAskedForBeforeATaskFinishedDoesNotUndoIt()
    {
        var (_, htnComponent) = await SpawnNpc("KsHtnDiscardTaskMob", marked: false);

        await Server.WaitPost(() =>
        {
            htnComponent.Blackboard.SetValue("KsTestGo", true);
            htnComponent.Blackboard.SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string> { Marker });
        });

        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(htnComponent.Plan?.CurrentOperator, Is.TypeOf<KsHtnTestCopyValueOperator>(),
                "control: the better plan was not taken up");
            Assert.That(htnComponent.Blackboard.GetValue<int>("KsTestValue"), Is.EqualTo(2),
                "a plan from before the running task finished wrote the old value back");
        });
    }
}
