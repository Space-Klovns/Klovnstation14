using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;

namespace Content.Server._KS14.Flood;

/// <summary>
/// An infection form can approach a dead host only if it can still latch onto it.
/// </summary>
public sealed partial class KsFloodCorpseCon : UtilityConsideration
{
    [Dependency] private KsFloodSystem _flood = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _flood.CanPursueCorpse(ownerUid, targetUid) ? 1f : 0f;
}
