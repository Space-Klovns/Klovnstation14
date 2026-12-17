using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     The "none found" end of a search for cover to break off to (an optional search, then this one, gated on its key being
///         missing, with the move and the hold after it gated on the key being there): records the failure when the plan starts
///         (<see cref="KsNpcSurviveSystem.StartCoverSearchBackoff"/>), and the plan ends with it. The NPC then fights on and does
///         not search again until <see cref="KsNpcSurviveSettings.CoverSearchRetryTime"/> has passed. A plan that loses to the
///         running one records nothing.
/// </summary>
public sealed partial class BackOffCoverSearchOperator : KsInstantOperator
{
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        _ksNpcSurviveSystem.StartCoverSearchBackoff(ownerUid);
    }
}
