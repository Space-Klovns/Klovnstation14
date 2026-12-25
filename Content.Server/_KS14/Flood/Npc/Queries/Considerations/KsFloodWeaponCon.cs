using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.Queries.Considerations;

/// <summary>
/// Scores items by how good a weapon they are to a Flood form.
/// </summary>
public sealed partial class KsFloodWeaponCon : UtilityConsideration
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
        => _weaponSystem.WeaponScore(ownerUid, targetUid);
}
