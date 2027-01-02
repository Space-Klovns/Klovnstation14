using Content.Server.NPC;
using Content.Server._KS14.Flood.Npc.Weapons;
using Content.Server._KS14.NPC.HTN.Preconditions;

namespace Content.Server._KS14.Flood.Npc.HTN.Preconditions;

/// <summary>
/// Met if the best weapon held has at least the given rank.
/// </summary>
public sealed partial class KsFloodWeaponPrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;

    /// <summary>
    /// The lowest rank that meets the precondition.
    /// </summary>
    [DataField]
    public KsFloodWeaponRank Minimum;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
        => _weaponSystem.HeldWeaponRank(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) >= Minimum;
}
