using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.Queries.Considerations;

/// <summary>
/// Scores items that are a better weapon than any the NPC holds.
/// </summary>
public sealed partial class KsFloodWeaponCon : UtilityConsideration
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _weaponSystem.WeaponUpgradeScore(ownerUid, targetUid);
}
