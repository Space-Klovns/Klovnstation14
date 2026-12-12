using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Shared._KS14.Planet;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Queries.Considerations;

/// <summary>
///     How far the owner believes a hostile to be, as a fraction of <see cref="MaxRange"/>, or 1 for one it knows nothing
///         of. For hostiles out of sight: unlike <c>TargetDistanceCon</c>, this goes by where it thinks they are, not
///         where they really are.
/// </summary>
public sealed partial class ContactDistanceCon : KsBelievedContactCon
{
    [Dependency] private KsPlanetWrapSystem _planetWrapSystem = default!;

    [DataField(required: true)]
    public float MaxRange;

    protected override float UnknownScore => 1f;

    protected override float GetBelievedScore(EntityUid ownerUid, EntityUid targetUid, EntityCoordinates believedCoordinates)
    {
        if (!_planetWrapSystem.TryDistance(EntityManager.TransformQuery.GetComponent(ownerUid).Coordinates, believedCoordinates, out var distance))
            return UnknownScore;

        return Math.Clamp(distance / MaxRange, 0f, 1f);
    }
}
