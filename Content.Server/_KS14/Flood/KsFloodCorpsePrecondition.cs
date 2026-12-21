using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._KS14.Flood;

/// <summary>
/// Abort the approach if another infector has claimed the corpse, it was revived, or it was removed.
/// </summary>
public sealed partial class KsFloodCorpsePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodSystem _flood = default!;

    public override bool IsMet(NPCBlackboard blackboard)
        => blackboard.TryGetValue<EntityUid>("FloodCorpse", out var corpse, _entityManager) &&
           _flood.CanPursueCorpse(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), corpse);
}
