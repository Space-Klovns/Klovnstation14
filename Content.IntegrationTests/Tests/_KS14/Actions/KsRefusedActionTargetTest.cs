#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;

namespace Content.IntegrationTests.Tests._KS14.Actions;

/// <summary>
///     A client's request to use an action on a target the server refuses does nothing, rather than performing the
///         action again on the target before it.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedActionsSystem))]
public sealed class KsRefusedActionTargetTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const float ActionRange = 5f;

    private readonly EntProtoId _performer = "KsRefusedTargetTestPerformer";
    private readonly EntProtoId _entityAction = "KsRefusedTargetTestEntityAction";
    private readonly EntProtoId _worldAction = "KsRefusedTargetTestWorldAction";

    // Each action marks an entity with TimedDespawn when it is performed: the target, or the performer for the world one.
    [TestPrototypes]
    private static readonly string Prototypes = @$"
- type: entity
  id: KsRefusedTargetTestPerformer
  components:
  - type: Actions

- type: entity
  abstract: true
  id: KsRefusedTargetTestBaseAction
  components:
  - type: Action
    raiseOnAction: true
    checkCanInteract: false
    checkConsciousness: false
  - type: TargetAction
    range: {ActionRange}
    checkCanAccess: false
  - type: AddComponentsOnTrigger
    targetUser: true
    components:
    - type: TimedDespawn
      lifetime: 600

- type: entity
  parent: KsRefusedTargetTestBaseAction
  id: KsRefusedTargetTestEntityAction
  components:
  - type: EntityTargetAction
    event: !type:KsTriggerOnActionPerformedEntityTargetActionEvent
  - type: TriggerOnActionPerformed
    userIsTarget: true

- type: entity
  parent: KsRefusedTargetTestBaseAction
  id: KsRefusedTargetTestWorldAction
  components:
  - type: WorldTargetAction
    event: !type:KsTriggerOnActionPerformedWorldTargetActionEvent
  - type: TriggerOnActionPerformed
";

    [Test]
    public async Task RefusedEntityTargetDoesNotRepeatTheLastOne()
    {
        var map = await Pair.CreateTestMap();
        var (_, actionUid) = await StartWithAction(map.GridCoords, _entityAction);

        EntityUid nearUid = default;
        EntityUid farUid = default;
        await Server.WaitPost(() =>
        {
            nearUid = SSpawnAtPosition(null, map.GridCoords);
            farUid = SSpawnAtPosition(null, OutOfRange(map.GridCoords));
        });

        await Request(new RequestPerformActionEvent(SEntMan.GetNetEntity(actionUid), SEntMan.GetNetEntity(nearUid)));
        await TakeMark(nearUid);

        await Request(new RequestPerformActionEvent(SEntMan.GetNetEntity(actionUid), SEntMan.GetNetEntity(farUid)));
        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(SEntMan.HasComponent<TimedDespawnComponent>(nearUid), Is.False, "the action was performed again on the target before the refused one");
            Assert.That(SEntMan.HasComponent<TimedDespawnComponent>(farUid), Is.False, "the action was performed on a target out of range");
        }));
    }

    [Test]
    public async Task RefusedWorldTargetDoesNotRepeatTheLastOne()
    {
        var map = await Pair.CreateTestMap();
        var (performerUid, actionUid) = await StartWithAction(map.GridCoords, _worldAction);

        await Request(new RequestPerformActionEvent(SEntMan.GetNetEntity(actionUid), SEntMan.GetNetCoordinates(map.GridCoords)));
        await TakeMark(performerUid);

        await Request(new RequestPerformActionEvent(SEntMan.GetNetEntity(actionUid), SEntMan.GetNetCoordinates(OutOfRange(map.GridCoords))));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<TimedDespawnComponent>(performerUid), Is.False, "the action was performed though its target was refused"));
    }

    private static EntityCoordinates OutOfRange(EntityCoordinates coordinates)
        => new(coordinates.EntityId, coordinates.X + ActionRange * 2f, coordinates.Y);

    /// <summary>
    ///     Puts the player in a performer that has the action.
    /// </summary>
    private async Task<(EntityUid PerformerUid, EntityUid ActionUid)> StartWithAction(EntityCoordinates coordinates, EntProtoId action)
    {
        EntityUid performerUid = default;
        EntityUid? actionUid = null;
        await Server.WaitAssertion(() =>
        {
            performerUid = SSpawnAtPosition(_performer, coordinates);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, performerUid);
            actionUid = Server.System<SharedActionsSystem>().AddAction(performerUid, action);
            Assert.That(actionUid, Is.Not.Null, "precondition: the performer has the action");
        });
        await Pair.RunTicksSync(5);
        return (performerUid, actionUid!.Value);
    }

    /// <summary>
    ///     Checks that the action was performed, and takes its mark off so that another use shows.
    /// </summary>
    private async Task TakeMark(EntityUid markedUid)
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.RemoveComponent<TimedDespawnComponent>(markedUid), "precondition: the action is performed on a target in range"));
    }

    /// <summary>
    ///     Sends the request straight to the server, without the client checking or predicting it first.
    /// </summary>
    private async Task Request(RequestPerformActionEvent request)
    {
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(request));
        await Pair.RunTicksSync(10);
    }
}
