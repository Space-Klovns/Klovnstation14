using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner, alone in its fight, must not move closer to a hostile for a shot or a search: see
///         <see cref="KsNpcLoneSurvivorSystem.IsLoneCloseInBarred"/>. Never met for an NPC that is not alone, so
///         <c>invert: true</c> gates closing in and leaves every other NPC as it was.
/// </summary>
public sealed partial class LoneCloseInBarredPrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcLoneSurvivorSystem _ksNpcLoneSurvivorSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcLoneSurvivorSystem.IsLoneCloseInBarred(blackboard.GetOwner());
    }
}
