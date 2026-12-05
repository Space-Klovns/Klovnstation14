using Content.Shared.Doors.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     An anchored airlock of a raid's grid, with its tile and the zone it belongs to.
/// </summary>
public readonly record struct KsRaidAirlock(EntityUid Uid, Vector2i Tile, int Zone);

public sealed partial class KsRaidTileSystem
{
    [Dependency] private EntityQuery<AirlockComponent> _airlockQuery = default!;

    /// <summary>
    ///     Every anchored airlock on the grid that belongs to a zone. A door belongs to the zone of a room it opens
    ///         into, or, opening into none, to the zone of its tile.
    /// </summary>
    public List<KsRaidAirlock> GetAirlocks(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        var zoneOfRoomTile = new Dictionary<Vector2i, int>();
        foreach (var room in raidMapComponent.Rooms)
        {
            foreach (var tile in room.Tiles)
            {
                zoneOfRoomTile[tile] = room.Zone;
            }
        }

        var zoneOfTile = GetZoneOfTiles(raidMapComponent, grid);
        var airlocks = new List<KsRaidAirlock>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            if (!_airlockQuery.HasComp(childUid))
                continue;

            var transformComponent = Transform(childUid);
            if (!transformComponent.Anchored)
                continue;

            var tile = _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates);
            if (GetDoorZone(tile, zoneOfRoomTile, zoneOfTile) is { } zone)
                airlocks.Add(new KsRaidAirlock(childUid, tile, zone));
        }

        return airlocks;
    }

    private static int? GetDoorZone(Vector2i tile, Dictionary<Vector2i, int> zoneOfRoomTile, Dictionary<Vector2i, int> zoneOfTile)
    {
        foreach (var offset in Neighbours)
        {
            if (zoneOfRoomTile.TryGetValue(tile + offset, out var roomZone))
                return roomZone;
        }

        return zoneOfTile.TryGetValue(tile, out var zone) ? zone : null;
    }
}
