using Content.Shared._KS14.Gathering;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Gathering;

/// <summary>
///     Server half of <see cref="KsSharedGatheringPredictionSystem"/>: nothing to predict here, the real rock is
///         deleted and loot spawned normally.
/// </summary>
public sealed partial class KsGatheringPredictionSystem : KsSharedGatheringPredictionSystem
{
    public override void DeleteKeptGathered(EntityUid gathered)
    {
    }

    public override void SpawnKeptLoot(EntProtoId prototype, EntityCoordinates coordinates)
    {
    }
}
