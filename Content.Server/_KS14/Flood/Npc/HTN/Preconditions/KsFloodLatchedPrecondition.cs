using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Content.Shared._KS14.Flood.Infection;

namespace Content.Server._KS14.Flood.Npc.HTN.Preconditions;

/// <summary>
/// Whether an infector is, or is not, latched onto a host.
/// </summary>
public sealed partial class KsFloodLatchedPrecondition : HTNPrecondition
{
    [Dependency] private KsFloodLatchSystem _latchSystem = default!;

    [DataField]
    public bool Latched = true;

    public override bool IsMet(NPCBlackboard blackboard)
        => _latchSystem.IsLatched(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) == Latched;
}
