using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     First task of a solo NPC's search for cover (<see cref="KsNpcSoloSystem.RecordAttempt"/>): records that it looked, while
///         planning, because a failed plan has no effects and a search that finds no spot would otherwise run on every replan.
/// </summary>
public sealed partial class RecordSoloAttemptOperator : HTNOperator
{
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;

    [DataField(required: true)]
    public KsNpcSoloAction Action;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        _ksNpcSoloSystem.RecordAttempt(blackboard.GetOwner(), Action);
        return (true, null);
    }
}
