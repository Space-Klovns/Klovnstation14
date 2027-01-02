#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;

namespace Content.IntegrationTests.Tests._KS14.Actions;

/// <summary>
///     A client's request to use an entity-target action on an entity the server doesn't have is refused quietly.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedActionsSystem))]
public sealed class KsEntityTargetActionMissingTargetTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _action = "KsMissingTargetTestAction";
    private readonly EntProtoId _performer = "KsMissingTargetTestPerformer";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsMissingTargetTestPerformer
  components:
  - type: Actions

- type: entity
  id: KsMissingTargetTestAction
  components:
  - type: Action
    raiseOnAction: true
    checkCanInteract: false
    checkConsciousness: false
    useDelay: 600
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
";

    [Test]
    public async Task RequestForAMissingTargetIsRefused()
    {
        var map = await Pair.CreateTestMap();
        EntityUid targetUid = default;
        EntityUid actionUid = default;
        NetEntity missingNetEntity = default;

        await Server.WaitAssertion(() =>
        {
            var performerUid = SSpawnAtPosition(_performer, map.GridCoords);
            targetUid = SSpawnAtPosition(null, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, performerUid);

            var addedUid = Server.System<SharedActionsSystem>().AddAction(performerUid, _action);
            Assert.That(addedUid, Is.Not.Null, "precondition: the performer has the action");
            actionUid = addedUid!.Value;

            var missingUid = SSpawnAtPosition(null, map.GridCoords);
            missingNetEntity = SEntMan.GetNetEntity(missingUid);
            SEntMan.DeleteEntity(missingUid);
            Assert.That(SEntMan.TryGetEntity(missingNetEntity, out _), Is.False, "precondition: the server can't resolve the target");
        });
        await Pair.RunTicksSync(5);

        Assert.That(async () => await RequestAction(actionUid, missingNetEntity),
            Throws.Nothing,
            "a request for a missing target threw on the server");
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<ActionComponent>(actionUid).Cooldown, Is.Null, "the action was performed on a missing target"));

        // The same request with a target that exists goes through, so the one above did reach the action.
        await RequestAction(actionUid, SEntMan.GetNetEntity(targetUid));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<TimedDespawnComponent>(targetUid), "the action did not reach a target that exists");
            Assert.That(SEntMan.GetComponent<ActionComponent>(actionUid).Cooldown, Is.Not.Null, "performing the action did not start its cooldown");
        });
    }

    /// <summary>
    ///     Sends the request straight to the server, without the client predicting it first.
    /// </summary>
    private async Task RequestAction(EntityUid actionUid, NetEntity targetNetEntity)
    {
        var request = new RequestPerformActionEvent(SEntMan.GetNetEntity(actionUid), targetNetEntity);
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(request));
        await Pair.RunTicksSync(10);
    }
}
