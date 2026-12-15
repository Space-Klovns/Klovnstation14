using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Gathering;

/// <summary>
///     Client-only side of predicted gathering: deleting the rock a kept projectile gathered ahead of the server, and
///         spawning the placeholder for its loot. The server implements both as no-ops; the shared system only calls
///         them for a kept client copy.
/// </summary>
public abstract partial class KsSharedGatheringPredictionSystem : EntitySystem
{
    public abstract void DeleteKeptGathered(EntityUid gathered);

    public abstract void SpawnKeptLoot(EntProtoId prototype, EntityCoordinates coordinates);
}
