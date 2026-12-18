using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Minigames.Modifiers;

/// <summary>
///     Free-tile picking for an arena map: a random non-blocked floor tile on one of the map's grids. Used by the
///         teleport, monster-pod, shelling and minefield modifiers so they all respect the same "free" rule.
/// </summary>
public sealed partial class KsModifierArenaTilesSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>A random free tile on a grid of <paramref name="map"/>, or false when none is found.</summary>
    public bool TryPickFreeTile(EntityUid? map, out EntityCoordinates coordinates, int attempts = 20)
    {
        coordinates = default;
        if (map == null)
            return false;

        var grids = GetGrids(map.Value);
        if (grids.Count == 0)
            return false;

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var grid = _random.Pick(grids);
            var gridComp = Comp<MapGridComponent>(grid);
            var tiles = new List<TileRef>();
            foreach (var tile in _map.GetAllTiles(grid, gridComp))
                tiles.Add(tile);

            if (tiles.Count == 0)
                continue;

            var tileRef = _random.Pick(tiles);
            if (_turf.IsTileBlocked(tileRef, CollisionGroup.Impassable))
                continue;

            coordinates = _map.ToCoordinates(tileRef, gridComp);
            return true;
        }

        return false;
    }

    /// <summary>Every free floor tile on the map, for a modifier that wants the whole list (the minefield).</summary>
    public List<TileRef> GetFreeTiles(EntityUid map)
    {
        var tiles = new List<TileRef>();
        var query = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var grid, out var transform))
        {
            if (transform.MapUid != map)
                continue;

            foreach (var tile in _map.GetAllTiles(uid, grid))
            {
                if (!_turf.IsTileBlocked(tile, CollisionGroup.Impassable))
                    tiles.Add(tile);
            }
        }

        return tiles;
    }

    private List<EntityUid> GetGrids(EntityUid map)
    {
        var grids = new List<EntityUid>();
        var query = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.MapUid == map)
                grids.Add(uid);
        }

        return grids;
    }
}
