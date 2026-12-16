using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     Puts how far the owner looks for cover to break off to (<see cref="KsNpcSurviveSettings.CoverRange"/>) in
///         <see cref="Key"/>, for a later search's <c>maxRangeKey</c>, as a plan effect. With no range set it writes nothing,
///         and the search keeps its own reach.
/// </summary>
public sealed partial class GetBreakOffCoverRangeOperator : HTNOperator
{
    [Dependency] private KsNpcSurviveSystem _ksNpcSurviveSystem = default!;

    [DataField(required: true)]
    public string Key = default!;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (_ksNpcSurviveSystem.GetCoverRange(blackboard.GetOwner()) is not { } coverRange)
            return (true, null);

        return (true, new Dictionary<string, object> { { Key, coverRange } });
    }
}
