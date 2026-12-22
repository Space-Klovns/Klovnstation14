using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._KS14.Flood.Npc.HTN;

/// <summary>
/// Met while the NPC's own thrown grenade is primed, to keep it out of combat until it has gone off.
/// </summary>
public sealed partial class KsFloodGrenadePrecondition : HTNPrecondition
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    public override bool IsMet(NPCBlackboard blackboard)
        => _weaponSystem.IsEvadingGrenade(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
}
