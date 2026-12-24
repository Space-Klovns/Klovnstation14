using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server._KS14.Flood.Npc.Coordination;

namespace Content.Server._KS14.Flood.Npc.HTN.Preconditions;

/// <summary>
/// Abort the approach if another infector has claimed the corpse, it was revived, or it was removed.
/// </summary>
public sealed partial class KsFloodCorpsePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;

    /// <summary>
    /// Blackboard key holding the corpse.
    /// </summary>
    [DataField]
    public string TargetKey = "KsFloodCorpse";

    public override bool IsMet(NPCBlackboard blackboard)
        => blackboard.TryGetValue<EntityUid>(TargetKey, out var corpseUid, _entityManager) &&
           _coordinationSystem.CanPursueCorpse(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), corpseUid);
}
