using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server._KS14.Flood.Npc.Weapons;

namespace Content.Server._KS14.Flood.Npc.HTN.Preconditions;

/// <summary>
/// Met if the form has an empty gun to drop or a better weapon to make active.
/// </summary>
public sealed partial class KsFloodWeaponUnreadyPrecondition : HTNPrecondition
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    public override bool IsMet(NPCBlackboard blackboard)
        => _weaponSystem.NeedsReadying(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
}
