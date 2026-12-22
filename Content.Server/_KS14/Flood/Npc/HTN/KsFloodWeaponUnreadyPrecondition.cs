using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Met if the form has an empty gun to drop or a better weapon to make active.
/// </summary>
public sealed partial class KsFloodWeaponUnreadyPrecondition : HTNPrecondition
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    public override bool IsMet(NPCBlackboard blackboard)
        => _weaponSystem.NeedsReadying(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
}
