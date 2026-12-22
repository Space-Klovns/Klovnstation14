using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Met if the best weapon held has at least the given rank: 1 a melee weapon, 2 a grenade, 3 a gun.
/// </summary>
public sealed partial class KsFloodWeaponPrecondition : HTNPrecondition
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    [DataField]
    public int Minimum;

    [DataField]
    public bool Invert;

    public override bool IsMet(NPCBlackboard blackboard)
        => (_weaponSystem.HeldWeaponRank(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) >= Minimum) != Invert;
}
