using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidBreachSystem
{
    /// <summary>
    ///     The wall tiles a fissure bites at its ends (<see cref="Content.Shared._KS14.Extraction.Themes.Hazards.KsRaidZoneBreaches.WallBites"/>):
    ///         past each end tile of the room, the tile in line with it, where it is wall and nothing but void lies
    ///         beyond it and wall or void to its sides, so the hole can only ever open onto the void.
    /// </summary>
    private static List<Vector2i> GetWallBites(
        KsRaidMapComponent raidMap,
        RoomOutline outline,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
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
                if (outline.RoomTiles.Contains(endTile) && CanBite(raidMap, outline, tiles, wall, outward))
                    bites.Add(wall);
            }
        }

        return bites;
    }

    private static bool CanBite(
        KsRaidMapComponent raidMap,
        RoomOutline outline,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i wall,
        Vector2i outward)
    {
        if (outline.RoomTiles.Contains(wall) || !IsWall(raidMap, tiles, wall))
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
}
