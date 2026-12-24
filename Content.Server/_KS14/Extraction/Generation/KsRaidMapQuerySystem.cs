using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Questions about a built raid map, asked while it is played: where to put someone. Reads the layout off
///         <see cref="KsRaidMapComponent"/>; draws from the round's random, not from the raid's seed.
/// </summary>
public sealed partial class KsRaidMapQuerySystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    ///     Where to put someone sent into the raid: the middle of one of its insertion tiles, at random.
    /// </summary>
    public bool TryPickInsertionTile(Entity<KsRaidMapComponent?> raidMap, out EntityCoordinates coordinates)
    {
        coordinates = default;

        if (!Resolve(raidMap.Owner, ref raidMap.Comp, logMissing: false)
            || raidMap.Comp.InsertionTiles.Count == 0
            || !_gridQuery.TryComp(raidMap.Comp.GridUid, out var gridComponent))
            return false;

        var tile = _random.Pick(raidMap.Comp.InsertionTiles);
        coordinates = _mapSystem.GridTileToLocal(raidMap.Comp.GridUid, gridComponent, tile);
        return true;
    }

    /// <summary>
    ///     How many random tiles of the deepest zone are tried for one nothing stands on, before any of them will do.
    /// </summary>
    private const int RelocationTries = 16;

    /// <summary>
    ///     Where raw bluespace puts back what has decohered fully, the pocket's energy minimum: a tile of a room of
    ///         the deepest zone, at random, one nothing stands on where such a tile turns up.
    /// </summary>
    public bool TryPickRelocationTile(Entity<KsRaidMapComponent?> raidMap, out EntityCoordinates coordinates)
    {
        coordinates = default;

        if (!Resolve(raidMap.Owner, ref raidMap.Comp, logMissing: false)
            || !_gridQuery.TryComp(raidMap.Comp.GridUid, out var gridComponent))
            return false;

        var rooms = new ValueList<KsRaidRoom>();
        foreach (var room in raidMap.Comp.Rooms)
        {
            if (room.Zone == raidMap.Comp.DeepestZone && room.Tiles.Count > 0 && KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Points))
                rooms.Add(room);
        }

        if (rooms.Count == 0)
            return false;

        var gridUid = raidMap.Comp.GridUid;
        var tile = Vector2i.Zero;
        for (var attempt = 0; attempt < RelocationTries; attempt++)
        {
            var room = rooms[_random.Next(rooms.Count)];
            tile = room.Tiles[_random.Next(room.Tiles.Count)];
            if (!_turfSystem.IsTileBlocked(gridUid, tile, CollisionGroup.MobMask, grid: gridComponent))
                break;
        }

        coordinates = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
        return true;
    }
}
