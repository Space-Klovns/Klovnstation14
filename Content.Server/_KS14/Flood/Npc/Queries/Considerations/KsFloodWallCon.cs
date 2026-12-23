using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Server._KS14.Flood.Npc.Abilities;

namespace Content.Server._KS14.Flood.Npc.Queries.Considerations;

/// <summary>
/// Only ordinary station walls and windows with valid floor support are targets.
/// </summary>
public sealed partial class KsFloodWallCon : UtilityConsideration
{
    [Dependency] private KsFloodWallConversionSystem _conversion = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _conversion.IsConvertible(targetUid) && !_conversion.IsClaimedByAnother(ownerUid, targetUid) ? 1f : 0f;
}
