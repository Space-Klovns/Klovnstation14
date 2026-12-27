using Content.Server._KS14.NPC.LineOfFire;
using Content.Server.NPC.Queries.Considerations;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Queries.Considerations;

/// <summary>
///     1 if the next round from what the owner is holding would get to the spot it believes a hostile to be at: glass stops a
///         bullet and not a laser. 0 if not, or if it knows nothing of the hostile. Sight is not enough to shoot at a spot
///         (see <see cref="NpcLineOfFireSystem"/>).
/// </summary>
public sealed partial class KsContactInLineOfFireCon : KsBelievedContactCon
{
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;

    [DataField(required: true)]
    public float Radius;

    protected override float GetBelievedScore(EntityUid ownerUid, EntityUid targetUid, EntityCoordinates believedCoordinates)
    {
        // Half a tile past the radius, as the line-of-sight considerations do, for standing at a spot's edge.
        return _npcLineOfFireSystem.HasLineOfFire(ownerUid, believedCoordinates, Radius + 0.5f, targetUid: targetUid) ? 1f : 0f;
    }
}
