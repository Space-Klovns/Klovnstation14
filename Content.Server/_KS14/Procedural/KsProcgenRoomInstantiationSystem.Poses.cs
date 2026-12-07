using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>Translation-invariant mounting and captured component compatibility; no live collision or support claim.</summary>
    internal bool TryCheckPlacement(KsProcgenRoomEntityExtraction extraction, string roomId, Vector2i origin,
        int quarterTurns, int maximumEntityProbes, out int entityProbes, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default, KsProcgenSourceWorkLedger? sourceWork = null)
    {
        entityProbes = 0; issue = null;
        if (extraction == null || quarterTurns is < 0 or > 3 || maximumEntityProbes is < 0 or > 65_536 ||
            origin.X is < -1_000_000 or > 1_000_000 || origin.Y is < -1_000_000 or > 1_000_000)
            return Reject("InvalidRoomPlacementInput", "Mounting checks require bounded captured inputs.", out issue);
        var room = extraction.Rooms.SingleOrDefault(room => room.Room.RoomAssetId == roomId);
        if (room == null) return Reject("RoomInstantiationMissingRoom", "No captured room has the requested identity.", out issue);
        foreach (var entity in room.Entities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entityProbes >= maximumEntityProbes || sourceWork?.Spend(KsProcgenSourceWorkKind.EligibilityMembers) == false)
                return Reject("RoomPlacementProbeBudget", "Mounting checks exceeded their shared entity allowance.", out issue);
            entityProbes++;
            if (!TryCheckSourceLifecycle(entity, out issue)) return false;
            if (!entity.HasComponentContract)
                return Reject("RoomInstantiationComponentContractRequired", "Native room eligibility requires captured component membership.", out issue);
            if (!entity.HasNetworkContract)
                return Reject("RoomInstantiationNetworkContractRequired", "Native room eligibility requires captured network declarations.", out issue);
            if (!entity.HasReferenceShapeContract)
                return Reject("RoomInstantiationReferenceShapeContractRequired", "Native room eligibility requires captured reference-bearing shapes.", out issue);
            if (!entity.HasEffectiveReferenceContract)
                return Reject("RoomInstantiationEffectiveReferenceContractRequired", "Native room eligibility requires captured effective reference images.", out issue);
            if (!entity.HasConstructorDefaultContract)
                return Reject("RoomInstantiationConstructorContractRequired", "Native room eligibility requires captured constructor defaults.", out issue);
            foreach (var flag in entity.ComponentNetwork)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entityProbes >= maximumEntityProbes || sourceWork?.Spend(KsProcgenSourceWorkKind.EligibilityMembers) == false)
                    return Reject("RoomPlacementProbeBudget", "Network eligibility exceeded its shared inspection allowance.", out issue);
                entityProbes++;
                if (!Factory.TryGetRegistration(flag.ComponentType, out _))
                    return Reject("RoomInstantiationComponentRegistrationDrift", "A captured network component registration disappeared.", out issue);
                if (KsProcgenComponentNetworkContract.UnsupportedChange(flag, Factory) is { } networkIssue)
                    return Reject(networkIssue, "The native allocator cannot realize this source network override.", out issue);
            }
            foreach (var component in entity.UninspectedComponentTypes)
            {
                if (entityProbes >= maximumEntityProbes || sourceWork?.Spend(KsProcgenSourceWorkKind.EligibilityMembers) == false)
                    return Reject("RoomPlacementProbeBudget", "Compatibility checks exceeded their shared inspection allowance.", out issue);
                entityProbes++;
                if (!Factory.IsIgnored(component))
                    return Reject("RoomInstantiationUninspectedComponent", "A source member has an unverified native component schema.", out issue);
            }
            if (!TryPose(entity, room.Room.GridYamlUid, origin, quarterTurns, out _, out _, out issue)) return false;
        }
        return true;
    }

    private static bool MatchesPose(TransformComponent transformComponent, Vector2 position, double rotation, bool preservePose)
    {
        var actualPosition = transformComponent.LocalPosition;
        var actualRotation = transformComponent.LocalRotation;
        return float.IsFinite(actualPosition.X) && float.IsFinite(actualPosition.Y) && double.IsFinite(actualRotation.Theta) &&
            float.IsFinite(position.X) && float.IsFinite(position.Y) && double.IsFinite(rotation) &&
            (!preservePose || Vector2.Distance(actualPosition, position) <= 0.00001f &&
                Math.Abs(Angle.ShortestDistance(actualRotation, new Angle(rotation)).Theta) <= 0.000001);
    }

    private static bool TryPose(KsProcgenExtractedMapEntity entity, int gridYamlUid, Vector2i origin, int quarterTurns,
        out Vector2 position, out double rotation, out KsProcgenIssue? issue)
    {
        // Rotate about the center of cell (0,0); descendants keep their parent-local poses.
        var root = entity.ParentYamlUid == gridYamlUid;
        position = root ? RotatePoint(entity.RoomPosition, quarterTurns) + new Vector2(origin.X, origin.Y) : entity.LocalPosition;
        rotation = entity.LocalRotationRadians + (root ? KsProcgenRotation.ToEngineAngle(quarterTurns).Theta : 0.0);
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !double.IsFinite(rotation))
            return Reject("RoomInstantiationNonFinitePose", "Captured placements require finite positions and rotations.", out issue);
        if (entity.Anchored && (!root || MathF.Abs(position.X - MathF.Floor(position.X) - 0.5f) > 0.00001f ||
                MathF.Abs(position.Y - MathF.Floor(position.Y) - 0.5f) > 0.00001f))
            return Reject("RoomInstantiationAnchoredPoseUnsupported", "Anchored members must be grid roots at exact tile centers.", out issue);
        if (entity.NoLocalRotation && rotation != 0.0)
            return Reject("RoomInstantiationRotationUnsupported", "The placement rotates a member that forbids local rotation.", out issue);
        issue = null; return true;
    }
}
