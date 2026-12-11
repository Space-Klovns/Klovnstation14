using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Interaction;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     Turns the owner to face the coordinates in <see cref="TargetKey"/>, as <c>RotateToTargetOperator</c> does for an angle.
///         Finishes at once when the key is missing, the owner has no rotation speed, or it is on the spot.
/// </summary>
public sealed partial class FaceCoordinatesOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    private RotateToFaceSystem _rotateToFaceSystem = default!;
    private SharedTransformSystem _transformSystem = default!;

    [DataField(required: true)]
    public string TargetKey = default!;

    [DataField]
    public string RotationSpeedKey = NPCBlackboard.RotateSpeed;

    [DataField]
    public Angle Tolerance = Angle.FromDegrees(5);

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _rotateToFaceSystem = sysManager.GetEntitySystem<RotateToFaceSystem>();
        _transformSystem = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var ownerUid = blackboard.GetOwner();
        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var targetCoordinates, _entityManager) ||
            !blackboard.TryGetValue<float>(RotationSpeedKey, out var rotateSpeed, _entityManager))
        {
            return HTNOperatorStatus.Finished;
        }

        var ownerPosition = _transformSystem.GetWorldPosition(ownerUid);
        var offset = _transformSystem.ToMapCoordinates(targetCoordinates).Position - ownerPosition;
        if (offset.LengthSquared() < 0.01f)
            return HTNOperatorStatus.Finished;

        return _rotateToFaceSystem.TryRotateTo(ownerUid, offset.ToWorldAngle(), frameTime, Tolerance, rotateSpeed)
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Continuing;
    }
}
