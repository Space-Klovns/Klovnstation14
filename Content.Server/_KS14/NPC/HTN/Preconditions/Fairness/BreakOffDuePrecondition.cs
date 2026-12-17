using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Fairness;

/// <summary>
///     Met while the owner is hurt enough to break off to cover, and may: see <see cref="KsNpcSurviveSystem.IsBreakOffDue"/>.
///         Never met for an NPC without <see cref="KsNpcFairnessComponent.Survive"/>.
/// </summary>
public sealed partial class BreakOffDuePrecondition : KsInvertiblePrecondition
{
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        return _ksNpcSurviveSystem.IsBreakOffDue(blackboard.GetOwner());
    }
}
