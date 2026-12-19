using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.TargetShape;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Combat;

/// <summary>
///     Writes where to walk to hit the target at <see cref="TargetKey"/> into <see cref="CoordinatesKey"/>, for a
///         <c>MoveToOperator</c> after it: for a vehicle, a free spot beside its hull nearest the owner, which follows the
///         hull (<see cref="NpcTargetShapeSystem.TryGetApproachOffset"/>); for anything else, or a hull with no free spot,
///         what is at <see cref="OriginKey"/> (<c>TargetCoordinates</c>), as if it were copied. Every tile under a hull is a
///         wall on the navmesh, so a path to its middle never ends, and the branch would never plan. Pure: a plan effect.
/// </summary>
public sealed partial class KsMeleeApproachOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private NpcTargetShapeSystem _npcTargetShapeSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [DataField(required: true)]
    public string TargetKey = string.Empty;

    [DataField(required: true)]
    public string OriginKey = string.Empty;

    [DataField(required: true)]
    public string CoordinatesKey = string.Empty;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!blackboard.TryGetValue<EntityCoordinates>(OriginKey, out var coordinates, _entityManager))
            return (false, null);

        if (blackboard.TryGetValue<EntityUid>(TargetKey, out var targetUid, _entityManager) &&
            blackboard.TryGetValue<EntityCoordinates>(NPCBlackboard.OwnerCoordinates, out var ownerCoordinates, _entityManager) &&
            _npcTargetShapeSystem.TryGetApproachOffset(targetUid, _transformSystem.ToMapCoordinates(ownerCoordinates).Position, out var offset))
        {
            coordinates = new EntityCoordinates(targetUid, offset);
        }

        return (true, new Dictionary<string, object>
        {
            {CoordinatesKey, coordinates},
        });
    }
}
