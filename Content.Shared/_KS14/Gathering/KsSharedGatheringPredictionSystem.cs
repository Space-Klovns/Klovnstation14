using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Gathering;

/// <summary>
///     Client-only side of predicted gathering: the hide-until-confirmed marker on a rock a kept projectile gathered,
///         and the placeholder spawned for its loot. The server implements both as no-ops; the shared system only calls
///         them for a kept client copy.
/// </summary>
public abstract partial class KsSharedGatheringPredictionSystem : EntitySystem
{
    public abstract void MarkKeptGathered(EntityUid gathered);

    public abstract void SpawnKeptLoot(EntProtoId prototype, EntityCoordinates coordinates);
}
