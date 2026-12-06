using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner, ready to fire, has been refused a fire turn for a while: as many others as its limit allows are
///         already shooting its target. For a branch that takes it to cover or a new spot rather than leave it standing
///         there aiming. Never met for an NPC without fire turns. See <see cref="KsNpcFireTurnSystem"/>.
/// </summary>
public sealed partial class AwaitingFireTurnPrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcFireTurnSystem _ksNpcFireTurnSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcFireTurnSystem.IsAwaitingTurn(blackboard.GetOwner());
    }
}
