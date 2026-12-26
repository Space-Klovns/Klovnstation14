using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.HTN.Preconditions;

/// <summary>
/// Met while the weapon is near enough to go for, given who there is to fight.
/// </summary>
public sealed partial class KsFloodWeaponWorthFetchingPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    /// <summary>
    /// Blackboard key holding the weapon.
    /// </summary>
    [DataField]
    public string TargetKey = "KsFloodWeapon";

    public override bool IsMet(NPCBlackboard blackboard)
        => blackboard.TryGetValue<EntityUid>(TargetKey, out var weaponUid, _entityManager) &&
           _weaponSystem.IsWorthFetching(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), weaponUid);
}
