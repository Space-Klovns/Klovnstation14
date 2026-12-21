using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._KS14.Flood;

/// <summary>
/// Keep a combat form out of combat while its own thrown grenade is primed.
/// </summary>
public sealed partial class KsFloodGrenadePrecondition : HTNPrecondition
{
    [Dependency] private KsFloodSystem _flood = default!;

    public override bool IsMet(NPCBlackboard blackboard)
        => _flood.IsEvadingGrenade(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
}
