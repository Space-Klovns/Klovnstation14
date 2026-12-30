using Content.IntegrationTests.Fixtures;
using Content.Shared.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Trigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Trigger;

/// <summary>
///     Triggers that act on somebody other than the entity they are on.
/// </summary>
[TestFixture]
public sealed class KsTriggerTargetsTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _action = "KsTriggerTargetsTestAction";
    private readonly EntProtoId _device = "KsTriggerTargetsTestDevice";
    private readonly EntProtoId _closet = "KsTriggerTargetsTestCloset";
    private readonly EntProtoId _mob = "KsTriggerTargetsTestMob";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTriggerTargetsTestAction
  components:
  - type: Action
    raiseOnAction: true
  - type: TargetAction
    range: -1
    checkCanAccess: false
  - type: EntityTargetAction
    event: !type:KsTriggerOnActionPerformedEntityTargetActionEvent
  - type: TriggerOnActionPerformed
    userIsTarget: true
  - type: AddComponentsOnTrigger
    targetUser: true
    components:
    - type: TimedDespawn
      lifetime: 600

- type: entity
  id: KsTriggerTargetsTestDevice
  components:
  - type: EntityStorageOnTrigger
    keysIn:
    - storage
    targetUser: true
    mode: Open
    force: true
  - type: SetHtnEnabledOnTrigger
    keysIn:
    - npc
    targetUser: true
    enabled: false

- type: entity
  parent: ClosetBase
  id: KsTriggerTargetsTestCloset

- type: entity
  id: KsTriggerTargetsTestMob
  components:
  - type: HTN
    rootTask:
      task: IdleCompound
";

    /// <summary>
    ///     An action whose trigger goes to its target goes to that, and not to whoever used it.
    /// </summary>
    [Test]
    public async Task AnActionsTriggerReachesItsTarget()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var performerUid = SSpawnAtPosition(null, map.GridCoords);
            var targetUid = SSpawnAtPosition(null, map.GridCoords);
            var actionUid = SSpawnAtPosition(_action, map.GridCoords);
            var actionsSystem = Server.System<SharedActionsSystem>();

            Assert.That(actionsSystem.SetEventTarget(actionUid, targetUid), "precondition: the action takes a target");
            actionsSystem.PerformAction(performerUid, (actionUid, SEntMan.GetComponent<ActionComponent>(actionUid)));

            Assert.That(SEntMan.HasComponent<Robust.Shared.Spawners.TimedDespawnComponent>(targetUid), "the trigger did not reach the target");
            Assert.That(SEntMan.HasComponent<Robust.Shared.Spawners.TimedDespawnComponent>(performerUid), Is.False, "the trigger went to whoever used the action");
        });
    }

    /// <summary>
    ///     A device that is no closet and no NPC opens a closet, and stops an NPC, that it is triggered with.
    /// </summary>
    [Test]
    public async Task ADeviceActsOnWhatItIsTriggeredWith()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var deviceUid = SSpawnAtPosition(_device, map.GridCoords);
            var closetUid = SSpawnAtPosition(_closet, map.GridCoords);
            var mobUid = SSpawnAtPosition(_mob, map.GridCoords);
            var triggerSystem = Server.System<TriggerSystem>();

            Server.System<NPCSystem>().WakeNPC(mobUid, SEntMan.GetComponent<HTNComponent>(mobUid));
            Assert.That(SEntMan.GetComponent<EntityStorageComponent>(closetUid).Open, Is.False, "precondition: the closet is shut");
            Assert.That(SEntMan.HasComponent<ActiveNPCComponent>(mobUid), "precondition: the NPC is awake");

            triggerSystem.Trigger(deviceUid, user: closetUid, key: "storage");
            triggerSystem.Trigger(deviceUid, user: mobUid, key: "npc");

            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<EntityStorageComponent>(closetUid).Open, "the closet did not open");
                Assert.That(SEntMan.HasComponent<ActiveNPCComponent>(mobUid), Is.False, "the NPC did not go to sleep");
            });
        });
    }
}
