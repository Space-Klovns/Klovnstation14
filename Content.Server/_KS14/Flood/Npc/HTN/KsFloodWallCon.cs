using Content.Server._KS14.Flood.Biomass;
using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Only ordinary station walls with valid floor support are targets.
/// </summary>
public sealed partial class KsFloodWallCon : UtilityConsideration
{
    [Dependency] private KsFloodWallConversionSystem _conversion = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _conversion.IsConvertible(targetUid) ? 1f : 0f;
}
