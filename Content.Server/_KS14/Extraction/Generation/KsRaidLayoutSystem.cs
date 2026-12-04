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
    /// <param name="core">
    ///     The dungeon's structural core, its room indices into <paramref name="dungeonRooms"/>; null if it has none.
    ///         Its rooms are the deepest zone and its connector rooms the one before; nobody is put in there, and
    ///         nobody gets out there unless the theme allows it. The map fails unless every connector joins the
    ///         core to the rest, there are as many as its layer asks for, and the core is walked into only through them.
    /// </param>
    public bool TryBuildLayout(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        KsRaidThemePrototype theme,
        System.Random random,
        [NotNullWhen(false)] out string? failure,
        KsDungeonCore? core = null)
    {
        if (theme.RequireCore && core == null)
        {
            failure = "the theme needs a structural core and the dungeon has none";
            return false;
        }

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
        var raidRoomOf = new Dictionary<int, int>();
        foreach (var roomIndex in reachableRoomIndices)
        {
            var dungeonRoom = dungeonRooms[roomIndex];
            var room = new KsRaidRoom
            {
                Bounds = dungeonRoom.Bounds,
                Role = GetRole(core, roomIndex),
                IsGenerator = core?.GeneratorRoom == roomIndex,
            };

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
            raidRoomOf[roomIndex] = rooms.Count;
            rooms.Add(room);
        }

        // With a core, the outer rooms share every zone but the deepest.
        var outerZoneCount = core == null ? theme.Zones.Count : Math.Max(theme.Zones.Count - 1, 1);
        var outerRoomCount = rooms.FindAll(room => room.Role == KsRaidRoomRole.Outer).Count;
        if (outerRoomCount < outerZoneCount)
        {
            failure = $"{outerRoomCount} rooms outside any core can be walked to, fewer than the {outerZoneCount} zones they fill";
            return false;
        }

        var connectors = new List<KsRaidConnector>();
        if (core != null && !CheckCore(core, dungeonRooms, tiles, component, rooms, raidRoomOf, connectors, out failure))
            return false;

        // Nobody is put into the core or its connectors; extraction points stay out of them unless the theme says.
        var insertionCandidates = new List<Vector2i>();
        var extractionPool = new List<Vector2i>();
        foreach (var room in rooms)
        {
            var isOuter = room.Role == KsRaidRoomRole.Outer;
            if (!isOuter && !theme.AllowCoreExtraction)
                continue;

            foreach (var tile in room.Tiles)
            {
                if ((tiles[tile] & KsRaidTileFlags.MobFree) == 0)
                    continue;

                extractionPool.Add(tile);
                if (isOuter)
                    insertionCandidates.Add(tile);
            }
        }

        insertionCandidates.Sort(CompareTiles);
        extractionPool.Sort(CompareTiles);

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

        if (core == null)
        {
            AssignZones(rooms, theme);
        }
        else
        {
            AssignZones(rooms.FindAll(room => room.Role == KsRaidRoomRole.Outer), theme, outerZoneCount);

            foreach (var room in rooms)
            {
                if (room.Role == KsRaidRoomRole.Core)
                    room.Zone = Math.Max(theme.Zones.Count - 1, 0);
                else if (room.Role == KsRaidRoomRole.Connector)
                    room.Zone = Math.Max(theme.Zones.Count - 2, 0);
            }
        }

        var deepestZone = 0;
        foreach (var room in rooms)
        {
            deepestZone = Math.Max(deepestZone, room.Zone);
        }

        var extractionCandidates = new List<Vector2i>();
        foreach (var tile in extractionPool)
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
        raidMapComponent.CoreBounds = core?.Bounds;
        raidMapComponent.Connectors = connectors;
        raidMapComponent.GeneratorRoom = core?.GeneratorRoom is { } generator && raidRoomOf.TryGetValue(generator, out var generatorRoom)
            ? generatorRoom
            : null;

        failure = null;
        return true;
    }

    /// <summary>
    ///     The structural core of whichever dungeon has one, its room indices shifted to index every dungeon's rooms
    ///         one after another, as the layout is given them. Null if none has a core.
    /// </summary>
    public static KsDungeonCore? FlattenCore(List<Dungeon> dungeons)
    {
        var offset = 0;
        foreach (var dungeon in dungeons)
        {
            if (dungeon.KsCore is { } core)
            {
                var flattened = new KsDungeonCore
                {
                    Bounds = core.Bounds,
                    Layout = core.Layout,
                    MinConnectors = core.MinConnectors,
                    GeneratorRoom = core.GeneratorRoom + offset,
                };

                foreach (var roomIndex in core.CoreRooms)
                {
                    flattened.CoreRooms.Add(roomIndex + offset);
                }

                foreach (var connector in core.Connectors)
                {
                    flattened.Connectors.Add(connector with { Room = connector.Room + offset });
                }

                flattened.CoreCorridorTiles.UnionWith(core.CoreCorridorTiles);
                return flattened;
            }

            offset += dungeon.Rooms.Count;
        }

        return null;
    }

    private static KsRaidRoomRole GetRole(KsDungeonCore? core, int roomIndex)
    {
        if (core == null)
            return KsRaidRoomRole.Outer;

        if (core.CoreRooms.Contains(roomIndex))
            return KsRaidRoomRole.Core;

        return core.IsConnector(roomIndex) ? KsRaidRoomRole.Connector : KsRaidRoomRole.Outer;
    }

    /// <summary>
    ///     The core's guarantees: some core room can be walked to; every connector room's corridors reached both its
    ///         doors, and they can be walked to; there are as many as the core's layer asks for at least; and nothing
    ///         outside reaches the core without passing through a connector room. Fills <paramref name="connectors"/>.
    /// </summary>
    private static bool CheckCore(
        KsDungeonCore core,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> component,
        List<KsRaidRoom> rooms,
        Dictionary<int, int> raidRoomOf,
        List<KsRaidConnector> connectors,
        [NotNullWhen(false)] out string? failure)
    {
        if (!rooms.Exists(room => room.Role == KsRaidRoomRole.Core))
        {
            failure = "no room of the core can be walked to";
            return false;
        }

        // Every connector room joins both sides: one that does not is a dead end with a walled door, never played.
        var blocked = new HashSet<Vector2i>();
        foreach (var connector in core.Connectors)
        {
            blocked.UnionWith(dungeonRooms[connector.Room].Tiles);
            blocked.Add(connector.OuterDoor);
            blocked.Add(connector.InnerDoor);

            if (!connector.Joined
                || !raidRoomOf.TryGetValue(connector.Room, out var raidRoom)
                || !component.Contains(connector.OuterDoor)
                || !component.Contains(connector.InnerDoor))
            {
                failure = $"connector room {connector.Room} ({connector.Prototype}) does not join the core to the rest";
                return false;
            }

            connectors.Add(new KsRaidConnector(raidRoom, connector.OuterDoor, connector.InnerDoor));
        }

        if (connectors.Count == 0 || connectors.Count < core.MinConnectors)
        {
            failure = $"{connectors.Count} connector rooms join the core to the rest, its layer asks for at least {core.MinConnectors}";
            return false;
        }

        // Everything inside: the core's rooms and corridors.
        var coreTiles = new HashSet<Vector2i>(core.CoreCorridorTiles);
        foreach (var roomIndex in core.CoreRooms)
        {
            coreTiles.UnionWith(dungeonRooms[roomIndex].Tiles);
        }

        // Walk from every outer room with the connectors shut.
        var queue = new Queue<Vector2i>();
        var visited = new HashSet<Vector2i>();
        foreach (var room in rooms)
        {
            if (room.Role != KsRaidRoomRole.Outer)
                continue;

            foreach (var tile in room.Tiles)
            {
                if (!blocked.Contains(tile) && visited.Add(tile))
                    queue.Enqueue(tile);
            }
        }

        while (queue.TryDequeue(out var tile))
        {
            if (coreTiles.Contains(tile))
            {
                failure = $"the core can be reached around the connectors, at {tile}";
                return false;
            }

            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (!blocked.Contains(next) && IsPassable(tiles, next) && visited.Add(next))
                    queue.Enqueue(next);
            }
        }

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
        AssignZones(rooms, theme, theme.Zones.Count);
    }

    /// <summary>
    ///     <see cref="AssignZones(List{KsRaidRoom}, KsRaidThemePrototype)"/> over the theme's first
    ///         <paramref name="zoneCount"/> zones only, the last of them catching the rest.
    /// </summary>
    public static void AssignZones(List<KsRaidRoom> rooms, KsRaidThemePrototype theme, int zoneCount)
    {
        zoneCount = Math.Min(zoneCount, theme.Zones.Count);
        if (zoneCount == 0 || rooms.Count < zoneCount)
        {
            foreach (var room in rooms)
            {
                room.Zone = zoneCount == 0 ? 0 : GetZone(theme, room.Distance, MaxRoomDistance(rooms), zoneCount);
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
            var zone = GetZone(theme, rooms[index].Distance, farthest, zoneCount);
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
        return GetZone(theme, distance, farthest, theme.Zones.Count);
    }

    private static int GetZone(KsRaidThemePrototype theme, int distance, int farthest, int zoneCount)
    {
        for (var zone = 0; zone < zoneCount; zone++)
        {
            if (distance <= theme.Zones[zone].MaxDistanceFraction * farthest)
                return zone;
        }

        return Math.Max(0, zoneCount - 1);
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
