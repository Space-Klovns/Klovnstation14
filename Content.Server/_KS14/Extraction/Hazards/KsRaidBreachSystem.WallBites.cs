using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared.Wall;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidBreachSystem
{
    /// <summary>
    ///     The wall tiles a fissure bites at its ends (<see cref="Content.Shared._KS14.Extraction.Themes.Hazards.KsRaidZoneBreaches.WallBites"/>):
    ///         past each end tile of the room, the tile in line with it, where it is wall and nothing but void lies
    ///         beyond it and wall or void to its sides, so the hole can only ever open onto the void. A wall carrying a
    ///         fitting that matters (<paramref name="mountedWalls"/>) is left standing.
    /// </summary>
    internal static List<Vector2i> GetWallBites(
        KsRaidMapComponent raidMap,
        HashSet<Vector2i> roomTiles,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> mountedWalls,
        bool rowsAlongX,
        List<KsFissureSpan> fissure)
    {
        var bites = new List<Vector2i>();
        if (fissure.Count == 0)
            return bites;

        foreach (var (end, step) in new[] { (fissure[0], -1), (fissure[^1], 1) })
        {
            var outward = TileAt(rowsAlongX, step, 0);
            for (var row = end.Low; row <= end.High; row++)
            {
                var endTile = TileAt(rowsAlongX, end.Column, row);
                var wall = endTile + outward;
                if (roomTiles.Contains(endTile) && !mountedWalls.Contains(wall) && CanBite(raidMap, roomTiles, tiles, wall, outward))
                    bites.Add(wall);
            }
        }

        return bites;
    }

    private static bool CanBite(
        KsRaidMapComponent raidMap,
        HashSet<Vector2i> roomTiles,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i wall,
        Vector2i outward)
    {
        if (roomTiles.Contains(wall) || !IsWall(raidMap, tiles, wall))
            return false;

        // Straight on, only void; to the sides, void or wall.
        if (tiles.ContainsKey(wall + outward))
            return false;

        var aside = new Vector2i(outward.Y, outward.X);
        return IsWallOrVoid(raidMap, tiles, wall + aside) && IsWallOrVoid(raidMap, tiles, wall - aside);
    }

    /// <summary>
    ///     A tile with something on it that stops a mob, not a door, and off every walk.
    /// </summary>
    private static bool IsWall(KsRaidMapComponent raidMap, Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return tiles.TryGetValue(tile, out var flags)
            && (flags & KsRaidTileFlags.Blocked) != 0
            && (flags & KsRaidTileFlags.Door) == 0
            && !raidMap.Distance.ContainsKey(tile);
    }

    private static bool IsWallOrVoid(KsRaidMapComponent raidMap, Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return !tiles.ContainsKey(tile) || IsWall(raidMap, tiles, tile);
    }

    /// <summary>
    ///     The tiles of the grid with something mounted on them that a hole must not take: a console, a sign, a switch,
    ///         anything with a wall mount that is no light fitting (lights are taken off the hole's edge by
    ///         <see cref="RemoveStrandedFittings"/>).
    /// </summary>
    private HashSet<Vector2i> GetMountedWalls(Entity<MapGridComponent> grid)
    {
        var mounted = new HashSet<Vector2i>();
        var query = AllEntityQuery<WallMountComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid != grid.Owner)
                continue;

            var tile = _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            if (!_raidTileSystem.TryGetMountTile(uid, tile, out _))
                mounted.Add(tile);
        }

        return mounted;
    }
}
