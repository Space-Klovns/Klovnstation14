using Content.Server.NPC;
using Content.Server.NPC.Systems;

namespace Content.Server._KS14.NPC.HTN.Preconditions;

/// <summary>
///     Met while the owner could walk in a straight line to what is at <see cref="TargetKey"/>: nothing anchored it bumps
///         into stands in between, glass, a railing or a field included. Seeing the target says nothing about this.
///         See <see cref="NPCSteeringSystem.KsIsStraightWalkClear"/>.
/// </summary>
public sealed partial class ClearWalkPrecondition : KsInvertiblePrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private NPCSteeringSystem _npcSteeringSystem = default!;

    [DataField(required: true)]
    public string TargetKey = string.Empty;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var targetUid, _entityManager) ||
            !_entityManager.TryGetComponent(targetUid, out TransformComponent? targetTransformComponent))
            return false;

        var ownerUid = blackboard.GetOwner();
        var ownerCoordinates = _entityManager.GetComponent<TransformComponent>(ownerUid).Coordinates;
        if (!ownerCoordinates.TryDistance(_entityManager, _transformSystem, targetTransformComponent.Coordinates, out var distance))
            return false;

        return _npcSteeringSystem.KsIsStraightWalkClear(ownerUid, targetTransformComponent.Coordinates, distance, targetUid: targetUid);
    }
}
