using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     Goes after a search for cover to break off to that found none (an optional search, then this one when its key is
///         missing): records the failure (<see cref="KsNpcSurviveSystem.StartCoverSearchBackoff"/>) and fails the branch, so
///         the NPC fights on and does not search again until <see cref="KsNpcSurviveSettings.CoverSearchRetryTime"/> has
///         passed. A failed plan has no effects, so the record is made here, while planning.
/// </summary>
public sealed partial class BackOffCoverSearchOperator : HTNOperator
{
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        _ksNpcSurviveSystem.StartCoverSearchBackoff(blackboard.GetOwner());
        return (false, null);
    }
}
