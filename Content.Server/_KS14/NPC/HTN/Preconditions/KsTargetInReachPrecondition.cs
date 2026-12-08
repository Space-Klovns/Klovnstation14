using Content.Server._KS14.NPC.TargetShape;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.HTN.Preconditions;

/// <summary>
///     <see cref="TargetInRangePrecondition"/> for something to hit: met while the owner's coordinates on the blackboard are
///         within the range at <see cref="RangeKey"/> of the target at <see cref="TargetKey"/>, measured to a vehicle's nearest
///         part (<see cref="NpcTargetShapeSystem.GetDistance"/>), as a swing measures it, and to the middle of anything else,
///         as before. A mob pressed against a hull is more than a tile from its middle, so measured to the middle a hull is
///         never in reach.
/// </summary>
public sealed partial class KsTargetInReachPrecondition : KsInvertiblePrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private NpcTargetShapeSystem _npcTargetShapeSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [DataField(required: true)]
    public string TargetKey = string.Empty;

    [DataField(required: true)]
    public string RangeKey = string.Empty;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        if (!blackboard.TryGetValue<EntityCoordinates>(NPCBlackboard.OwnerCoordinates, out var coordinates, _entityManager) ||
            !blackboard.TryGetValue<EntityUid>(TargetKey, out var targetUid, _entityManager) ||
            !_entityManager.TryGetComponent<TransformComponent>(targetUid, out var targetTransformComponent))
            return false;

        var range = blackboard.GetValueOrDefault<float>(RangeKey, _entityManager);
        if (!_npcTargetShapeSystem.HasShape(targetUid))
            return _transformSystem.InRange(coordinates, targetTransformComponent.Coordinates, range);

        var ownerMapCoordinates = _transformSystem.ToMapCoordinates(coordinates);
        return ownerMapCoordinates.MapId == targetTransformComponent.MapID &&
            _npcTargetShapeSystem.GetDistance(targetUid, ownerMapCoordinates.Position) <= range;
    }
}
