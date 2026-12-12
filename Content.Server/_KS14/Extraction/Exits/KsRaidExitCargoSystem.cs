using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction.Exits;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     A generation stage: lays each crate pad's cargo in the facility, <see cref="KsExtractionCratePadComponent.CargoCount"/>
///         crates on free room tiles that nothing else keeps clear, at least
///         <see cref="KsExtractionCratePadComponent.MinCargoDistance"/> steps by foot from the pad. Runs while the map is
///         paused, before the raid opens, so the loot pass stamps the crates.
/// </summary>
public sealed partial class KsRaidExitCargoSystem : EntitySystem
{
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private KsRaidReservations _raidReservations = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<KsExtractionCratePadComponent> _cratePadQuery = default!;

    public void Place(Entity<KsRaidMapComponent> raidMap, Entity<MapGridComponent> grid, System.Random random)
    {
        List<Vector2i>? freeRoomTiles = null;
        var points = raidMap.Comp.ExtractionPoints;
        for (var index = 0; index < points.Count && index < raidMap.Comp.ExtractionTiles.Count; index++)
        {
            if (!_cratePadQuery.TryComp(points[index], out var padComponent)
                || padComponent.Cargo is not { } cargo
                || padComponent.CargoCount <= 0)
                continue;

            // Read once, after the first pad that needs it, and kept up to date as crates take tiles.
            freeRoomTiles ??= GetFreeRoomTiles(raidMap, grid);

            var walk = WalkingDistance(raidMap.Comp.Distance, raidMap.Comp.ExtractionTiles[index]);
            foreach (var tile in PickTiles(freeRoomTiles, walk, padComponent.CargoCount, padComponent.MinCargoDistance, random))
            {
                freeRoomTiles.Remove(tile);
                Spawn(cargo, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
            }
        }
    }

    /// <summary>
    ///     Room tiles with nothing solid on them that no earlier stage keeps clear, outside the special rooms, in room order.
    /// </summary>
    private List<Vector2i> GetFreeRoomTiles(Entity<KsRaidMapComponent> raidMap, Entity<MapGridComponent> grid)
    {
        var flags = _raidTileSystem.ClassifyTiles(grid);
        var reserved = _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Hazards,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Plant,
            KsRaidReserve.CorridorLights,
            KsRaidReserve.Security,
            KsRaidReserve.PowerGrid);

        var free = new List<Vector2i>();
        var seen = new HashSet<Vector2i>();
        var rooms = raidMap.Comp.Rooms;
        for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
        {
            // A special room (the control room, the power room) is laid out whole by its prefab: nothing is added to it.
            if (raidMap.Comp.SpecialRooms.Contains(roomIndex))
                continue;

            foreach (var tile in rooms[roomIndex].Tiles)
            {
                if (seen.Add(tile)
                    && !reserved.Contains(tile)
                    && KsRaidTileSystem.GetFlags(flags, tile) == KsRaidTileFlags.Free)
                {
                    free.Add(tile);
                }
            }
        }

        return free;
    }

    /// <summary>
    ///     <paramref name="count"/> tiles that can be walked to: drawn among those at least
    ///         <paramref name="minDistance"/> steps away, or, short of enough of those, the farthest there are.
    /// </summary>
    private static List<Vector2i> PickTiles(
        List<Vector2i> freeRoomTiles,
        Dictionary<Vector2i, int> walk,
        int count,
        int minDistance,
        System.Random random)
    {
        var far = new List<Vector2i>();
        var near = new List<Vector2i>();
        foreach (var tile in freeRoomTiles)
        {
            if (!walk.TryGetValue(tile, out var distance))
                continue;

            (distance >= minDistance ? far : near).Add(tile);
        }

        // A partial Fisher-Yates over the far tiles: the first `count` are the draw.
        var picked = new List<Vector2i>(count);
        for (var index = 0; index < far.Count && picked.Count < count; index++)
        {
            var other = random.Next(index, far.Count);
            (far[index], far[other]) = (far[other], far[index]);
            picked.Add(far[index]);
        }

        if (picked.Count < count)
        {
            near.Sort((first, second) => walk[second].CompareTo(walk[first]));
            for (var index = 0; index < near.Count && picked.Count < count; index++)
            {
                picked.Add(near[index]);
            }
        }

        return picked;
    }

    /// <summary>
    ///     Steps by foot from <paramref name="source"/> over the tiles the layout found could be walked to.
    /// </summary>
    private static Dictionary<Vector2i, int> WalkingDistance(Dictionary<Vector2i, int> walkable, Vector2i source)
    {
        var distance = new Dictionary<Vector2i, int> { [source] = 0 };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(source);
        while (queue.TryDequeue(out var tile))
        {
            var nextDistance = distance[tile] + 1;
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (walkable.ContainsKey(next) && distance.TryAdd(next, nextDistance))
                    queue.Enqueue(next);
            }
        }

        return distance;
    }
}
