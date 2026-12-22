using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Maps;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Removes Flood structures that lost the floor under them.
/// </summary>
public sealed partial class KsFloodBiomassSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodBiomassComponent>();
        while (query.MoveNext(out var uid, out var biomassComponent))
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            // Allow the transform and grid to settle before destroying tissue that has lost support.
            // This also avoids spawning and deleting a loose structure in the same network state.
            if (IsSupported(uid))
            {
                biomassComponent.WasUnsupported = false;
                continue;
            }

            if (biomassComponent.WasUnsupported)
                QueueDel(uid);
            else
                biomassComponent.WasUnsupported = true;
        }
    }

    /// <summary>
    /// Whether a structure is anchored to a floor. One that is not dies shortly.
    /// </summary>
    public bool IsSupported(EntityUid uid)
    {
        var transformComponent = Transform(uid);
        return transformComponent.Anchored && transformComponent.GridUid is { } gridUid &&
               _gridQuery.TryComp(gridUid, out var gridComponent) &&
               _mapSystem.TryGetTileRef(gridUid, gridComponent, transformComponent.Coordinates, out var tileRef) &&
               !tileRef.Tile.IsEmpty && !_turfSystem.IsSpace(tileRef);
    }
}
