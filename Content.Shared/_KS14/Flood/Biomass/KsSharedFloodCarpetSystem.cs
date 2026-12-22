using Content.Shared.Maps;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Answers where there is Flood carpet.
/// </summary>
public abstract partial class KsSharedFloodCarpetSystem : EntitySystem
{
    [Dependency] protected SharedMapSystem MapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] protected EntityQuery<KsFloodCarpetComponent> CarpetQuery = default!;
    [Dependency] protected EntityQuery<MapGridComponent> GridQuery = default!;

    /// <summary>
    /// The carpet that forms, growths and other carpet lay.
    /// </summary>
    public static readonly EntProtoId<KsFloodCarpetComponent> CarpetPrototype = "KsFloodFloor";

    /// <summary>
    /// Whether the tile an entity is on has carpet.
    /// </summary>
    public bool IsOnCarpet(EntityUid uid)
    {
        var transformComponent = Transform(uid);
        return transformComponent.GridUid is { } gridUid && GridQuery.TryComp(gridUid, out var gridComponent) &&
               HasCarpet((gridUid, gridComponent),
                   MapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates));
    }

    /// <summary>
    /// Whether a tile has carpet.
    /// </summary>
    public bool HasCarpet(Entity<MapGridComponent> grid, Vector2i tile)
    {
        if (!MapSystem.TryGetTileRef(grid, grid.Comp, tile, out var tileRef) || tileRef.Tile.IsEmpty ||
            _turfSystem.IsSpace(tileRef))
            return false;

        foreach (var anchoredUid in MapSystem.GetAnchoredEntities(grid, grid.Comp, tile))
        {
            if (CarpetQuery.HasComp(anchoredUid) && !EntityManager.IsQueuedForDeletion(anchoredUid))
                return true;
        }

        return false;
    }
}
