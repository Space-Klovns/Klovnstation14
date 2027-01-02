using Content.Server.NPC;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Shared._KS14.Flood.Infection;

namespace Content.Server._KS14.Flood.Npc.HTN.Preconditions;

/// <summary>
/// Whether an infector is latched onto a host.
/// </summary>
public sealed partial class KsFloodLatchedPrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsFloodLatchSystem _latchSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
        => _latchSystem.IsLatched(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
}
