using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Which tiles the Flood can use.
/// </summary>
public sealed partial class KsFloodTileSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    /// <summary>
    /// The tile at an index, if it is a floor: it exists, is not empty and is not space.
    /// </summary>
    public bool TryGetSolidTile(Entity<MapGridComponent> grid, Vector2i tile, out TileRef tileRef)
    {
        return _mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out tileRef) &&
               !tileRef.Tile.IsEmpty && !_turfSystem.IsSpace(tileRef);
    }

    /// <summary>
    /// <see cref="TryGetSolidTile(Entity{MapGridComponent}, Vector2i, out TileRef)"/> for the tile at coordinates.
    /// </summary>
    public bool TryGetSolidTile(Entity<MapGridComponent> grid, EntityCoordinates coordinates, out TileRef tileRef)
    {
        return TryGetSolidTile(grid, _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, coordinates), out tileRef);
    }

    /// <summary>
    /// Whether a tile is a floor with nothing on it that blocks the given collision mask.
    /// </summary>
    public bool IsOpenTile(Entity<MapGridComponent> grid, Vector2i tile, CollisionGroup mask)
    {
        return TryGetSolidTile(grid, tile, out var tileRef) && !_turfSystem.IsTileBlocked(tileRef, mask);
    }
}
