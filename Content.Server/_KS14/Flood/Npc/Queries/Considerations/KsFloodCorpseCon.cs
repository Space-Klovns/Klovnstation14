using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Server._KS14.Flood.Npc.Coordination;

namespace Content.Server._KS14.Flood.Npc.Queries.Considerations;

/// <summary>
/// An infection form can approach a dead host only if it can still latch onto it.
/// </summary>
public sealed partial class KsFloodCorpseCon : UtilityConsideration
{
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _coordinationSystem.CanPursueCorpse(ownerUid, targetUid) ? 1f : 0f;
}
