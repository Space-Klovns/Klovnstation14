using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Fairness;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;

/// <summary>
///     Puts a solo NPC's reach for cover (<see cref="KsNpcSoloSettings.CoverRange"/>) in <see cref="CoverRangeKey"/>, and the
///         band a spot to fall back to must be in, from <see cref="KsNpcSoloSettings.FallBackRange"/> to that range past it
///         (<see cref="BandMinKey"/>, <see cref="BandMaxKey"/>), as plan effects, for a later <c>TacticalPosition</c>'s
///         <c>maxRangeKey</c> and range band. Writes nothing for an NPC without the settings.
/// </summary>
public sealed partial class GetSoloRangesOperator : HTNOperator
{
    [Dependency] private KsNpcSoloSystem _ksNpcSoloSystem = default!;

    [DataField]
    public string CoverRangeKey = "SoloCoverRange";

    [DataField]
    public string BandMinKey = "SoloBandMin";

    [DataField]
    public string BandMaxKey = "SoloBandMax";

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!_ksNpcSoloSystem.TryGetRanges(blackboard.GetOwner(), out var coverRange, out var fallBackRange))
            return (true, null);

        return (true, new Dictionary<string, object>
        {
            { CoverRangeKey, coverRange },
            { BandMinKey, fallBackRange },
            { BandMaxKey, fallBackRange + coverRange },
        });
    }
}
