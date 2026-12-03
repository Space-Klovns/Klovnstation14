using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Extraction;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Reads a freshly generated raid map and decides where things go on it: which rooms can be walked to, where
///         players are put in, where they get out, and how far by foot every tile is from the nearest way in. The
///         results go on <see cref="KsRaidMapComponent"/>; everything else reads them from there.
/// </summary>
/// <remarks>
///     Walking distance is a four-neighbour breadth-first search over passable tiles. Every random choice comes from
///         the <see cref="System.Random"/> passed in, and every candidate list is sorted first, so one seed gives one
///         layout.
/// </remarks>
public sealed partial class KsRaidLayoutSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<ClimbableComponent> _climbableQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [Flags]
    private enum KsRaidTileFlags : byte
    {
        None = 0,

        /// <summary>
        ///     A person can get onto it: floor, and nothing anchored on it that stops a walking mob, other than doors
        ///         (they open) and climbables (tables can be vaulted).
        /// </summary>
        Passable = 1 << 0,

        Door = 1 << 1,

        /// <summary>
        ///     Nothing anchored on it that a standing mob would collide with, tables included.
        /// </summary>
        MobFree = 1 << 2,
    }

    /// <summary>
    ///     Builds the layout of a generated raid map from the dungeon rooms on its facility grid and writes it to the
    ///         map's component. False, with the reason, when the map is not good enough to play on; the component is
    ///         left untouched.
    /// </summary>
    public bool TryBuildLayout(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        KsRaidThemePrototype theme,
        System.Random random,
        [NotNullWhen(false)] out string? failure)
    {
        var tiles = ClassifyTiles(grid);

        // Rooms in the order the dungeon gave them; each tile belongs to the first room that claims it.
        var roomOfTile = new Dictionary<Vector2i, int>();
        for (var roomIndex = 0; roomIndex < dungeonRooms.Count; roomIndex++)
        {
            foreach (var tile in dungeonRooms[roomIndex].Tiles)
            {
                roomOfTile.TryAdd(tile, roomIndex);
            }
        }

        // The walkable network that links the most rooms is the facility; anything cut off from it is not played.
        var component = FindLargestComponent(tiles, dungeonRooms, roomOfTile, out var reachableRoomIndices);
        if (reachableRoomIndices.Count < theme.MinReachableRooms)
        {
            failure = $"{reachableRoomIndices.Count} rooms can be walked between, the theme needs {theme.MinReachableRooms}";
            return false;
        }

        var rooms = new List<KsRaidRoom>();
        foreach (var roomIndex in reachableRoomIndices)
        {
            var dungeonRoom = dungeonRooms[roomIndex];
            var room = new KsRaidRoom { Bounds = dungeonRoom.Bounds };

            foreach (var tile in dungeonRoom.Tiles)
            {
                if (component.Contains(tile)
                    && roomOfTile[tile] == roomIndex
                    && (tiles[tile] & KsRaidTileFlags.Door) == 0)
                {
                    room.Tiles.Add(tile);
                }
            }

            if (room.Tiles.Count == 0)
                continue;

            room.Tiles.Sort(CompareTiles);
            rooms.Add(room);
        }

        if (rooms.Count < theme.Zones.Count)
        {
            failure = $"{rooms.Count} rooms can be walked to, fewer than the theme's {theme.Zones.Count} zones";
            return false;
        }

        var insertionCandidates = new List<Vector2i>();
        foreach (var room in rooms)
        {
            foreach (var tile in room.Tiles)
            {
                if ((tiles[tile] & KsRaidTileFlags.MobFree) != 0)
                    insertionCandidates.Add(tile);
            }
        }

        insertionCandidates.Sort(CompareTiles);

        if (insertionCandidates.Count < theme.InsertionCount)
        {
            failure = $"{insertionCandidates.Count} free room tiles for {theme.InsertionCount} insertions";
            return false;
        }

        var insertions = PickSpreadOut(tiles, insertionCandidates, theme.InsertionCount, random);
        var distance = WalkingDistance(tiles, insertions);

        foreach (var room in rooms)
        {
            room.Distance = int.MaxValue;
            foreach (var tile in room.Tiles)
            {
                room.Distance = Math.Min(room.Distance, distance[tile]);
            }
        }

        AssignZones(rooms, theme);

        var deepestZone = 0;
        foreach (var room in rooms)
        {
            deepestZone = Math.Max(deepestZone, room.Zone);
        }

        var extractionCandidates = new List<Vector2i>();
        foreach (var tile in insertionCandidates)
        {
            if (distance[tile] >= theme.MinExtractionDistance)
                extractionCandidates.Add(tile);
        }

        if (extractionCandidates.Count < theme.ExtractionCount)
        {
            failure = $"{extractionCandidates.Count} free room tiles at least {theme.MinExtractionDistance} steps from an insertion, for {theme.ExtractionCount} extractions";
            return false;
        }

        var extractions = PickSpreadOut(tiles, extractionCandidates, theme.ExtractionCount, random);

        var raidMapComponent = raidMap.Comp;
        raidMapComponent.InsertionTiles = insertions;
        raidMapComponent.ExtractionTiles = extractions;
        raidMapComponent.Distance = distance;
        raidMapComponent.Rooms = rooms;
        raidMapComponent.DeepestZone = deepestZone;

        failure = null;
        return true;
    }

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
            if (room.Zone == raidMap.Comp.DeepestZone && room.Tiles.Count > 0)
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

    /// <summary>
    ///     Puts each room in a zone by its <see cref="KsRaidRoom.Distance"/>, as a fraction of the farthest room's: the
    ///         first zone whose <see cref="KsRaidZone.MaxDistanceFraction"/> covers it, the last one otherwise. Then
    ///         no zone is left empty: where one would be, the boundary next to it moves by as few rooms as it takes,
    ///         keeping every nearer room in a zone no deeper than every farther one. Needs at least as many rooms as
    ///         zones.
    /// </summary>
    public static void AssignZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme)
    {
        var zoneCount = theme.Zones.Count;
        if (zoneCount == 0 || rooms.Count < zoneCount)
        {
            foreach (var room in rooms)
            {
                room.Zone = zoneCount == 0 ? 0 : GetZone(theme, room.Distance, MaxRoomDistance(rooms));
            }

            return;
        }

        // Nearest first; rooms as far as each other keep the layout's order, so one seed gives one result.
        var order = new List<int>(rooms.Count);
        for (var index = 0; index < rooms.Count; index++)
        {
            order.Add(index);
        }

        order.Sort((first, second) =>
        {
            var byDistance = rooms[first].Distance.CompareTo(rooms[second].Distance);
            return byDistance != 0 ? byDistance : first.CompareTo(second);
        });

        // firstOfZone[zone]: position in that order of the zone's first room. Zones by distance never decrease
        // along it, so counting the rooms of nearer zones gives it.
        var farthest = MaxRoomDistance(rooms);
        var firstOfZone = new int[zoneCount + 1];
        foreach (var index in order)
        {
            var zone = GetZone(theme, rooms[index].Distance, farthest);
            for (var deeper = zone + 1; deeper <= zoneCount; deeper++)
            {
                firstOfZone[deeper]++;
            }
        }

        // Each zone starts at least one room after the one before it and leaves at least one room for each zone
        // after it.
        firstOfZone[0] = 0;
        firstOfZone[zoneCount] = rooms.Count;
        for (var zone = 1; zone < zoneCount; zone++)
        {
            firstOfZone[zone] = Math.Clamp(firstOfZone[zone], firstOfZone[zone - 1] + 1, rooms.Count - (zoneCount - zone));
        }

        for (var zone = 0; zone < zoneCount; zone++)
        {
            for (var position = firstOfZone[zone]; position < firstOfZone[zone + 1]; position++)
            {
                rooms[order[position]].Zone = zone;
            }
        }
    }

    /// <summary>
    ///     The first zone whose <see cref="KsRaidZone.MaxDistanceFraction"/> of <paramref name="farthest"/> covers the
    ///         distance; the last one otherwise.
    /// </summary>
    public static int GetZone(KsRaidThemePrototype theme, int distance, int farthest)
    {
        for (var zone = 0; zone < theme.Zones.Count; zone++)
        {
            if (distance <= theme.Zones[zone].MaxDistanceFraction * farthest)
                return zone;
        }

        return Math.Max(0, theme.Zones.Count - 1);
    }

    private static int MaxRoomDistance(List<KsRaidRoom> rooms)
    {
        var farthest = 0;
        foreach (var room in rooms)
        {
            farthest = Math.Max(farthest, room.Distance);
        }

        return farthest;
    }

    /// <summary>
    ///     Every non-empty tile of the grid, with what stands on it.
    /// </summary>
    private Dictionary<Vector2i, KsRaidTileFlags> ClassifyTiles(Entity<MapGridComponent> grid)
    {
        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>();
        const int mobMask = (int) CollisionGroup.MobMask;
        const int mobLayer = (int) CollisionGroup.MobLayer;

        var tileEnumerator = _mapSystem.GetAllTiles(grid.Owner, grid.Comp);
        while (tileEnumerator.MoveNext(out var tileRef))
        {
            var flags = KsRaidTileFlags.Passable | KsRaidTileFlags.MobFree;

            var anchored = _mapSystem.GetAnchoredEntities(grid.Owner, grid.Comp, tileRef.Value.GridIndices);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (!_physicsQuery.TryComp(anchoredUid, out var physicsComponent) || !physicsComponent.CanCollide || !physicsComponent.Hard)
                    continue;

                var isDoor = _doorQuery.HasComp(anchoredUid);
                if (isDoor)
                    flags |= KsRaidTileFlags.Door;

                // Not only the Impassable layer: airlocks, machines and some walls block mobs through the Mid and
                // High layers alone.
                if ((physicsComponent.CollisionLayer & mobMask) != 0 && !isDoor && !_climbableQuery.HasComp(anchoredUid))
                    flags &= ~KsRaidTileFlags.Passable;

                if ((physicsComponent.CollisionLayer & mobMask) != 0 || (physicsComponent.CollisionMask & mobLayer) != 0)
                    flags &= ~KsRaidTileFlags.MobFree;
            }

            tiles[tileRef.Value.GridIndices] = flags;
        }

        return tiles;
    }

    /// <summary>
    ///     Splits the passable tiles into walkable networks and returns the one that touches the most rooms, with
    ///         the indices of those rooms in ascending order.
    /// </summary>
    private static HashSet<Vector2i> FindLargestComponent(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<Vector2i, int> roomOfTile,
        out List<int> roomIndices)
    {
        var visited = new HashSet<Vector2i>();
        var best = new HashSet<Vector2i>();
        roomIndices = new List<int>();

        for (var roomIndex = 0; roomIndex < dungeonRooms.Count; roomIndex++)
        {
            var roomTiles = new List<Vector2i>(dungeonRooms[roomIndex].Tiles);
            roomTiles.Sort(CompareTiles);

            foreach (var start in roomTiles)
            {
                if (visited.Contains(start) || !IsPassable(tiles, start))
                    continue;

                var component = new HashSet<Vector2i>();
                var touched = new SortedSet<int>();
                var queue = new Queue<Vector2i>();
                queue.Enqueue(start);
                visited.Add(start);

                while (queue.TryDequeue(out var tile))
                {
                    component.Add(tile);
                    if (roomOfTile.TryGetValue(tile, out var touchedRoom))
                        touched.Add(touchedRoom);

                    foreach (var offset in Neighbours)
                    {
                        var next = tile + offset;
                        if (IsPassable(tiles, next) && visited.Add(next))
                            queue.Enqueue(next);
                    }
                }

                if (touched.Count <= roomIndices.Count)
                    continue;

                best = component;
                roomIndices = new List<int>(touched);
            }
        }

        return best;
    }

    /// <summary>
    ///     Farthest-point sampling: the first pick is random, each next one is the candidate farthest by foot from
    ///         those already picked (ties broken at random).
    /// </summary>
    private static List<Vector2i> PickSpreadOut(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        List<Vector2i> candidates,
        int count,
        System.Random random)
    {
        var picked = new List<Vector2i>();
        if (count <= 0)
            return picked;

        picked.Add(candidates[random.Next(candidates.Count)]);

        var farthest = new List<Vector2i>();
        while (picked.Count < count)
        {
            var distance = WalkingDistance(tiles, picked);
            var best = -1;
            farthest.Clear();

            foreach (var candidate in candidates)
            {
                // Every candidate is in the same network as the picks, so each has a distance.
                var candidateDistance = distance[candidate];
                if (candidateDistance < best)
                    continue;

                if (candidateDistance > best)
                {
                    best = candidateDistance;
                    farthest.Clear();
                }

                farthest.Add(candidate);
            }

            picked.Add(farthest[random.Next(farthest.Count)]);
        }

        return picked;
    }

    /// <summary>
    ///     Steps by foot from the nearest source, for every passable tile that can be walked to from one.
    /// </summary>
    private static Dictionary<Vector2i, int> WalkingDistance(Dictionary<Vector2i, KsRaidTileFlags> tiles, List<Vector2i> sources)
    {
        var distance = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();

        foreach (var source in sources)
        {
            if (distance.TryAdd(source, 0))
                queue.Enqueue(source);
        }

        while (queue.TryDequeue(out var tile))
        {
            var nextDistance = distance[tile] + 1;
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (IsPassable(tiles, next) && distance.TryAdd(next, nextDistance))
                    queue.Enqueue(next);
            }
        }

        return distance;
    }

    private static bool IsPassable(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return tiles.TryGetValue(tile, out var flags) && (flags & KsRaidTileFlags.Passable) != 0;
    }

    private static int CompareTiles(Vector2i first, Vector2i second)
    {
        var byX = first.X.CompareTo(second.X);
        return byX != 0 ? byX : first.Y.CompareTo(second.Y);
    }
}
