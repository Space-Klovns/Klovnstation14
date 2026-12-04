using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     A door corridors may start or end at: a room's entrance that is not one end of a link, and the area a
    ///         corridor from it runs in (<see cref="KsCorridorRegions.AreaOfDoor"/>).
    /// </summary>
    private readonly record struct KsCorridorDoor(int Room, Vector2i Tile, Direction Side, KsDungeonArea Area);

    /// <summary>
    ///     A pair of corridor doors in different rooms, by index into the door list.
    /// </summary>
    private readonly record struct KsCorridorEdge(int DoorA, int DoorB, float Length);

    /// <summary>
    ///     <see cref="KsCorridorNetworkDunGen"/>
    /// </summary>
    private async Task KsPostGen(KsCorridorNetworkDunGen gen, Dungeon dungeon, HashSet<Vector2i> reservedTiles, Random random)
    {
        var rooms = dungeon.Rooms;
        var roomByTile = KsRoomIndexByTile(dungeon);
        var exteriorRoomsByTile = KsExteriorRoomsByTile(dungeon);
        var roomDoors = new List<Vector2i>();
        var regions = new KsCorridorRegions(dungeon, gen);

        // Rooms joined so far; links count.
        var componentOf = new int[rooms.Count];
        for (var i = 0; i < componentOf.Length; i++)
        {
            componentOf[i] = i;
        }

        var linkDoors = new HashSet<Vector2i>();

        foreach (var connection in dungeon.KsConnections)
        {
            if (connection.Kind != KsDungeonConnectionKind.Link)
                continue;

            linkDoors.Add(connection.DoorA);
            linkDoors.Add(connection.DoorB);
            KsUnion(componentOf, connection.RoomA, connection.RoomB);
        }

        // Corridors keep clear of link passages, so neither A* nor widening opens a passage's side walls.
        var expansion = (int) Math.Ceiling(gen.Width - 2);
        var passageClearance = Math.Max(expansion, 0) + 1;
        var passageZone = new HashSet<Vector2i>();

        foreach (var tile in dungeon.CorridorTiles)
        {
            for (var x = -passageClearance; x <= passageClearance; x++)
            {
                for (var y = -passageClearance; y <= passageClearance; y++)
                {
                    passageZone.Add(tile + new Vector2i(x, y));
                }
            }
        }

        var doors = new HashSet<Vector2i>(dungeon.Entrances);

        // A door PrefabDunGen gave a room that opens into the band kept clear around a core leads nowhere.
        for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
        {
            var room = rooms[roomIndex];

            for (var i = room.Entrances.Count - 1; i >= 0; i--)
            {
                var entrance = room.Entrances[i];

                if (linkDoors.Contains(entrance) || dungeon.KsDoorTiles.Contains(entrance))
                    continue;

                if (KsSideOf(room, entrance) is not { } side || regions.DoorAllowed(roomIndex, entrance + side.ToIntVec()))
                    continue;

                room.Entrances.RemoveAt(i);
                doors.Remove(entrance);
            }
        }

        // 0. Extra entrances, drawn for every side of every room in a fixed order.
        for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
        {
            var offset = random.Next(4);

            for (var i = 0; i < 4; i++)
            {
                var side = (Direction) ((i + offset) * 2 % 8);
                var wanted = random.Prob(gen.ExtraEntranceChance);

                KsRoomDoors(dungeon, roomIndex, roomDoors);

                if (!wanted || roomDoors.Count >= gen.MaxEntrancesPerRoom)
                    continue;

                KsTryAddCorridorDoor(dungeon, roomIndex, side, roomByTile, exteriorRoomsByTile, passageZone, reservedTiles, doors, roomDoors, regions);
            }
        }

        // Every group of joined rooms needs a door a corridor can reach.
        var groupHasDoor = new HashSet<int>();

        for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
        {
            foreach (var entrance in rooms[roomIndex].Entrances)
            {
                if (!linkDoors.Contains(entrance))
                    groupHasDoor.Add(KsFind(componentOf, roomIndex));
            }
        }

        for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
        {
            var group = KsFind(componentOf, roomIndex);

            if (groupHasDoor.Contains(group))
                continue;

            foreach (var side in KsSides)
            {
                KsRoomDoors(dungeon, roomIndex, roomDoors);

                if (KsTryAddCorridorDoor(dungeon, roomIndex, side, roomByTile, exteriorRoomsByTile, passageZone, reservedTiles, doors, roomDoors, regions))
                {
                    groupHasDoor.Add(group);
                    break;
                }

            }
        }

        // 1. Corridor doors, what corridors may not cross, and where they would rather not go.
        var corridorDoors = new List<KsCorridorDoor>();
        var corridorDoorTiles = new HashSet<Vector2i>();

        // Adds every entrance not yet listed; returns whether there were any.
        bool CollectCorridorDoors()
        {
            var before = corridorDoors.Count;

            for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
            {
                foreach (var entrance in rooms[roomIndex].Entrances)
                {
                    if (linkDoors.Contains(entrance) || !corridorDoorTiles.Add(entrance))
                        continue;

                    var side = KsSideOf(rooms[roomIndex], entrance) ??
                               (entrance + _grid.TileSizeHalfVector - rooms[roomIndex].Center).ToWorldAngle().GetCardinalDir();
                    corridorDoors.Add(new KsCorridorDoor(roomIndex, entrance, side, regions.AreaOfDoor(roomIndex, entrance)));
                }
            }

            return corridorDoors.Count > before;
        }

        CollectCorridorDoors();

        var excludedTiles = new HashSet<Vector2i>(dungeon.RoomExteriorTiles);
        excludedTiles.UnionWith(dungeon.RoomTiles);
        excludedTiles.UnionWith(passageZone);

        // As CorridorDunGen: stay off room walls unless there is no other way.
        var deterredTiles = new HashSet<Vector2i>();

        if (expansion >= 1)
        {
            foreach (var tile in dungeon.RoomExteriorTiles)
            {
                for (var x = -expansion; x <= expansion; x++)
                {
                    for (var y = -expansion; y <= expansion; y++)
                    {
                        var neighbor = tile + new Vector2i(x, y);

                        if (dungeon.RoomTiles.Contains(neighbor) ||
                            dungeon.RoomExteriorTiles.Contains(neighbor) ||
                            corridorDoorTiles.Contains(neighbor))
                        {
                            continue;
                        }

                        deterredTiles.Add(neighbor);
                    }
                }
            }
        }

        foreach (var door in corridorDoors)
        {
            deterredTiles.Remove(door.Tile + door.Side.ToIntVec());
        }

        // Corridors outside the core and inside it are built, widened and floored apart.
        var corridorTiles = new HashSet<Vector2i>();
        var coreCorridorTiles = new HashSet<Vector2i>();
        var allCorridorTiles = new HashSet<Vector2i>();
        var path = new List<Vector2i>();

        float OuterCost(Vector2i tile)
        {
            return Cost(tile, corridorTiles);
        }

        float CoreCost(Vector2i tile)
        {
            return Cost(tile, coreCorridorTiles);
        }

        float Cost(Vector2i tile, HashSet<Vector2i> regionTiles)
        {
            var mod = 1f;

            if (regionTiles.Contains(tile))
                mod *= 0.1f;

            if (deterredTiles.Contains(tile))
                mod *= 2f;

            return mod;
        }

        bool TryBuild(KsCorridorEdge edge)
        {
            var area = corridorDoors[edge.DoorA].Area;
            var isCore = area.Region == KsDungeonRegion.Core;
            var regionTiles = isCore ? coreCorridorTiles : corridorTiles;

            if (!_dungeon.KsTryFindCorridorPath(
                    corridorDoors[edge.DoorA].Tile,
                    corridorDoors[edge.DoorB].Tile,
                    gen.PathLimit,
                    excludedTiles,
                    regionTiles,
                    isCore ? CoreCost : OuterCost,
                    path,
                    isForbidden: regions.ForbiddenFor(area)))
            {
                return false;
            }

            regionTiles.UnionWith(path);
            allCorridorTiles.UnionWith(path);
            return true;
        }

        void Record(KsDungeonConnectionKind kind, KsCorridorEdge edge)
        {
            var doorA = corridorDoors[edge.DoorA];
            var doorB = corridorDoors[edge.DoorB];
            dungeon.KsConnections.Add(new KsDungeonConnection(kind, doorA.Room, doorB.Room, doorA.Tile, doorB.Tile));
        }

        // Every pair of corridor doors in different rooms, shortest first, ties broken by position.
        var edges = new List<KsCorridorEdge>();

        void BuildEdges()
        {
            edges.Clear();

            for (var a = 0; a < corridorDoors.Count; a++)
            {
                for (var b = a + 1; b < corridorDoors.Count; b++)
                {
                    // Never between rooms' own doors, and never between areas: a connector or gate room is the only way.
                    if (corridorDoors[a].Room == corridorDoors[b].Room || corridorDoors[a].Area != corridorDoors[b].Area)
                        continue;

                    var (first, second) = KsTileOrder(corridorDoors[a].Tile, corridorDoors[b].Tile) <= 0 ? (a, b) : (b, a);
                    edges.Add(new KsCorridorEdge(first, second, (corridorDoors[b].Tile - corridorDoors[a].Tile).Length));
                }
            }

            edges.Sort((x, y) =>
            {
                var comparison = x.Length.CompareTo(y.Length);
                if (comparison != 0)
                    return comparison;

                comparison = KsTileOrder(corridorDoors[x.DoorA].Tile, corridorDoors[y.DoorA].Tile);
                return comparison != 0 ? comparison : KsTileOrder(corridorDoors[x.DoorB].Tile, corridorDoors[y.DoorB].Tile);
            });
        }

        BuildEdges();

        var builtEdges = new HashSet<(int, int)>();
        var reachedDoors = new HashSet<int>();

        // 2. Spanning tree over rooms (Kruskal): an edge that cannot be built is skipped, never a room's own doors.
        var groups = 0;
        for (var i = 0; i < componentOf.Length; i++)
        {
            if (KsFind(componentOf, i) == i)
                groups++;
        }

        var treeEdges = 0;

        async Task<bool> JoinGroups()
        {
            foreach (var edge in edges)
            {
                if (groups <= 1)
                    break;

                var roomA = corridorDoors[edge.DoorA].Room;
                var roomB = corridorDoors[edge.DoorB].Room;

                if (KsFind(componentOf, roomA) == KsFind(componentOf, roomB))
                    continue;

                await SuspendDungeon();

                if (!ValidateResume())
                    return false;

                if (!TryBuild(edge))
                    continue;

                KsUnion(componentOf, roomA, roomB);
                groups--;
                treeEdges++;
                builtEdges.Add((edge.DoorA, edge.DoorB));
                reachedDoors.Add(edge.DoorA);
                reachedDoors.Add(edge.DoorB);
                Record(KsDungeonConnectionKind.Corridor, edge);
            }

            return true;
        }

        if (!await JoinGroups())
            return;

        // A group whose doors no corridor could reach (its space boxed in by walls and passages) gets a door on every
        // side that can take one, and the tree is tried again for it.
        if (groups > 1)
        {
            var roomsOfGroup = new Dictionary<int, int>();
            for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
            {
                var group = KsFind(componentOf, roomIndex);
                roomsOfGroup[group] = roomsOfGroup.GetValueOrDefault(group) + 1;
            }

            var mainGroup = -1;
            foreach (var (group, count) in roomsOfGroup)
            {
                if (mainGroup == -1 || count > roomsOfGroup[mainGroup] || count == roomsOfGroup[mainGroup] && group < mainGroup)
                    mainGroup = group;
            }

            for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
            {
                if (KsFind(componentOf, roomIndex) == mainGroup)
                    continue;

                foreach (var side in KsSides)
                {
                    KsRoomDoors(dungeon, roomIndex, roomDoors);
                    KsTryAddCorridorDoor(dungeon, roomIndex, side, roomByTile, exteriorRoomsByTile, passageZone, reservedTiles, doors, roomDoors, regions);
                }
            }

            var firstNew = corridorDoors.Count;
            if (CollectCorridorDoors())
            {
                for (var i = firstNew; i < corridorDoors.Count; i++)
                {
                    deterredTiles.Remove(corridorDoors[i].Tile + corridorDoors[i].Side.ToIntVec());
                }

                BuildEdges();

                if (!await JoinGroups())
                    return;
            }
        }

        // 3. A door the tree passes by is reached; one it missed gets a corridor of its own, or stops being a door.
        // A connector's doors are its only reason to exist: they get a corridor however far it has to go, and doors to
        // run it to if none can be reached. One that still gets none is walled like any other door to nowhere, and the
        // connector is left unjoined, for whatever uses the dungeon to turn down.
        var widened = new HashSet<Vector2i>(corridorTiles);
        WidenCorridor(dungeon, gen.Width, widened);
        var widenedCore = new HashSet<Vector2i>(coreCorridorTiles);
        WidenCorridor(dungeon, regions.CoreWidth, widenedCore);
        widened.UnionWith(widenedCore);
        var removedDoors = new List<KsCorridorDoor>();

        bool TryBuildSpur(KsCorridorEdge edge, KsDungeonArea area)
        {
            if (!TryBuild(edge))
                return false;

            builtEdges.Add((edge.DoorA, edge.DoorB));
            reachedDoors.Add(edge.DoorA);
            reachedDoors.Add(edge.DoorB);
            Record(KsDungeonConnectionKind.Spur, edge);

            // Later doors this spur passes by are reached too.
            var spur = new HashSet<Vector2i>(path);
            WidenCorridor(dungeon, area.Region == KsDungeonRegion.Core ? regions.CoreWidth : gen.Width, spur);
            widened.UnionWith(spur);
            return true;
        }

        for (var doorIndex = 0; doorIndex < corridorDoors.Count; doorIndex++)
        {
            var door = corridorDoors[doorIndex];

            if (reachedDoors.Contains(doorIndex) || widened.Contains(door.Tile + door.Side.ToIntVec()))
                continue;

            var joined = false;
            var isConnectorDoor = regions.IsConnector(door.Room);

            foreach (var edge in edges)
            {
                if (!isConnectorDoor && edge.Length > gen.LoopMaxLength)
                    break;

                if (edge.DoorA != doorIndex && edge.DoorB != doorIndex)
                    continue;

                await SuspendDungeon();

                if (!ValidateResume())
                    return;

                if (TryBuildSpur(edge, door.Area))
                {
                    joined = true;
                    break;
                }
            }

            // A connector or gate door no corridor reaches, as its area's doors are all on the far side of something
            // (link passages, the rooms themselves): the rooms of its area, nearest first, get a door on every side
            // that can take one, until a corridor reaches it from one of them.
            if (!joined && isConnectorDoor)
            {
                var regionRooms = new List<int>();
                for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
                {
                    if (regions.AreaOfRoom(roomIndex) == door.Area)
                        regionRooms.Add(roomIndex);
                }

                regionRooms.Sort((x, y) =>
                {
                    var comparison = (rooms[x].Center - door.Tile).LengthSquared().CompareTo((rooms[y].Center - door.Tile).LengthSquared());
                    return comparison != 0 ? comparison : x.CompareTo(y);
                });

                foreach (var roomIndex in regionRooms)
                {
                    foreach (var side in KsSides)
                    {
                        KsRoomDoors(dungeon, roomIndex, roomDoors);
                        KsTryAddCorridorDoor(dungeon, roomIndex, side, roomByTile, exteriorRoomsByTile, passageZone, reservedTiles, doors, roomDoors, regions);
                    }

                    var firstNew = corridorDoors.Count;
                    if (!CollectCorridorDoors())
                        continue;

                    for (var i = firstNew; i < corridorDoors.Count; i++)
                    {
                        deterredTiles.Remove(corridorDoors[i].Tile + corridorDoors[i].Side.ToIntVec());
                    }

                    BuildEdges();

                    foreach (var edge in edges)
                    {
                        var otherDoorIndex = edge.DoorA == doorIndex ? edge.DoorB : edge.DoorB == doorIndex ? edge.DoorA : -1;
                        if (otherDoorIndex < firstNew)
                            continue;

                        await SuspendDungeon();

                        if (!ValidateResume())
                            return;

                        if (TryBuildSpur(edge, door.Area))
                        {
                            joined = true;
                            break;
                        }
                    }

                    if (joined)
                        break;
                }
            }

            if (!joined)
                removedDoors.Add(door);
        }

        foreach (var door in removedDoors)
        {
            rooms[door.Room].Entrances.Remove(door.Tile);
            dungeon.KsDoorTiles.Remove(door.Tile);
            doors.Remove(door.Tile);
        }

        // 4. Loops where the walk they replace is long, up to a share of the tree's size.
        var loopBudget = (int) Math.Floor(gen.LoopFraction * treeEdges + 0.5f);
        var loops = 0;

        if (loopBudget > 0)
        {
            var removedTiles = new HashSet<Vector2i>();
            foreach (var door in removedDoors)
            {
                removedTiles.Add(door.Tile);
            }

            foreach (var edge in edges)
            {
                if (loops >= loopBudget || edge.Length > gen.LoopMaxLength)
                    break;

                if (builtEdges.Contains((edge.DoorA, edge.DoorB)))
                    continue;

                var start = corridorDoors[edge.DoorA].Tile;
                var end = corridorDoors[edge.DoorB].Tile;

                if (removedTiles.Contains(start) || removedTiles.Contains(end))
                    continue;

                await SuspendDungeon();

                if (!ValidateResume())
                    return;

                var straight = Math.Abs(end.X - start.X) + Math.Abs(end.Y - start.Y);
                var detour = (int) Math.Ceiling(gen.LoopMinDetour * straight);

                if (KsWalkIsShorterThan(dungeon, allCorridorTiles, doors, start, end, detour))
                    continue;

                if (!TryBuild(edge))
                    continue;

                builtEdges.Add((edge.DoorA, edge.DoorB));
                loops++;
                Record(KsDungeonConnectionKind.Loop, edge);
            }
        }

        // 5. As CorridorDunGen from here, the core's corridors with their own width and floor.
        WidenCorridor(dungeon, gen.Width, corridorTiles);
        WidenCorridor(dungeon, regions.CoreWidth, coreCorridorTiles);

        var setTiles = new List<(Vector2i, Tile)>();
        var tileDef = (ContentTileDefinition) _tileDefManager[gen.Tile];
        var coreTileDef = (ContentTileDefinition) _tileDefManager[gen.CoreTile ?? gen.Tile];

        foreach (var tile in corridorTiles)
        {
            if (reservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(tileDef, random)));
        }

        foreach (var tile in coreCorridorTiles)
        {
            if (reservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(coreTileDef, random)));
        }

        _maps.SetTiles(_gridUid, _grid, setTiles);
        dungeon.CorridorTiles.UnionWith(corridorTiles);
        dungeon.CorridorTiles.UnionWith(coreCorridorTiles);

        if (dungeon.KsCore is { } core)
        {
            core.CoreCorridorTiles.UnionWith(coreCorridorTiles);

            // A connector is joined when a corridor runs past each of its doors.
            for (var i = 0; i < core.Connectors.Count; i++)
            {
                var connector = core.Connectors[i];
                var connectorRoom = rooms[connector.Room];
                var innerSide = KsSideOf(connectorRoom, connector.InnerDoor);

                connector.Joined = corridorTiles.Contains(connector.OuterDoor + connector.Outward.ToIntVec()) &&
                                   innerSide is { } side &&
                                   coreCorridorTiles.Contains(connector.InnerDoor + side.ToIntVec());
                core.Connectors[i] = connector;
            }
        }

        if (dungeon.KsSectors is { } sectors)
        {
            // A gate is joined when a corridor runs past each of its doors.
            for (var i = 0; i < sectors.Gates.Count; i++)
            {
                var gate = sectors.Gates[i];
                var gateRoom = rooms[gate.Room];
                gate.Joined = KsSideOf(gateRoom, gate.DoorA) is { } sideA &&
                              KsSideOf(gateRoom, gate.DoorB) is { } sideB &&
                              corridorTiles.Contains(gate.DoorA + sideA.ToIntVec()) &&
                              corridorTiles.Contains(gate.DoorB + sideB.ToIntVec());
                sectors.Gates[i] = gate;
            }
        }

        dungeon.Rebuild();
        BuildCorridorExterior(dungeon);
    }

    /// <summary>
    ///     Adds a door at the middle of one side of a room if one fits there: that side has none, the tile is not
    ///         reserved, borders no other room, leads into open space, is clear of link passages and other doors,
    ///         and the room is open just inside it.
    /// </summary>
    private bool KsTryAddCorridorDoor(
        Dungeon dungeon,
        int roomIndex,
        Direction side,
        Dictionary<Vector2i, int> roomByTile,
        Dictionary<Vector2i, List<int>> exteriorRoomsByTile,
        HashSet<Vector2i> passageZone,
        HashSet<Vector2i> reservedTiles,
        HashSet<Vector2i> doors,
        List<Vector2i> roomDoors,
        KsCorridorRegions regions)
    {
        var room = dungeon.Rooms[roomIndex];

        foreach (var existing in roomDoors)
        {
            if (KsSideOf(room, existing) == side)
                return false;
        }

        var step = side.ToIntVec();
        var tile = KsSideDoor(room, side);
        var outside = tile + step;

        if (reservedTiles.Contains(tile) || passageZone.Contains(tile) || passageZone.Contains(outside))
            return false;

        // Connector rooms keep their two fixed doors only; any other door opens onto its own side of a core's edge.
        if (!regions.DoorAllowed(roomIndex, outside))
            return false;

        // As SetDungeonEntrance, and stricter: the door must open onto space a corridor can use.
        if (roomByTile.ContainsKey(tile + step * 2) ||
            roomByTile.ContainsKey(outside) ||
            exteriorRoomsByTile.ContainsKey(outside))
        {
            return false;
        }

        if (!exteriorRoomsByTile.TryGetValue(tile, out var bordered) || bordered.Count != 1 || bordered[0] != roomIndex)
            return false;

        foreach (var other in doors)
        {
            if (KsChebyshev(other, tile) <= 1)
                return false;
        }

        if (!KsTileFree(tile - step))
            return false;

        room.Entrances.Add(tile);
        dungeon.KsDoorTiles.Add(tile);
        doors.Add(tile);
        return true;
    }

    /// <summary>
    ///     Whether one can walk from <paramref name="start"/> to <paramref name="end"/> in fewer than
    ///         <paramref name="limit"/> steps over the floor laid so far (rooms, corridors, passages, doors).
    /// </summary>
    private static bool KsWalkIsShorterThan(
        Dungeon dungeon,
        HashSet<Vector2i> newCorridorTiles,
        HashSet<Vector2i> doors,
        Vector2i start,
        Vector2i end,
        int limit)
    {
        bool IsFloor(Vector2i tile)
        {
            return dungeon.RoomTiles.Contains(tile) ||
                   dungeon.CorridorTiles.Contains(tile) ||
                   newCorridorTiles.Contains(tile) ||
                   doors.Contains(tile);
        }

        var visited = new HashSet<Vector2i> { start };
        var frontier = new List<Vector2i> { start };
        var next = new List<Vector2i>();

        for (var depth = 1; depth < limit && frontier.Count > 0; depth++)
        {
            next.Clear();

            foreach (var tile in frontier)
            {
                foreach (var side in KsSides)
                {
                    var neighbor = tile + side.ToIntVec();

                    if (neighbor == end)
                        return true;

                    if (!IsFloor(neighbor) || !visited.Add(neighbor))
                        continue;

                    next.Add(neighbor);
                }
            }

            (frontier, next) = (next, frontier);
        }

        return false;
    }

    /// <summary>
    ///     Orders tiles by X, then Y.
    /// </summary>
    private static int KsTileOrder(Vector2i a, Vector2i b)
    {
        var comparison = a.X.CompareTo(b.X);
        return comparison != 0 ? comparison : a.Y.CompareTo(b.Y);
    }

    private static int KsFind(int[] componentOf, int room)
    {
        while (componentOf[room] != room)
        {
            componentOf[room] = componentOf[componentOf[room]];
            room = componentOf[room];
        }

        return room;
    }

    private static void KsUnion(int[] componentOf, int roomA, int roomB)
    {
        var rootA = KsFind(componentOf, roomA);
        var rootB = KsFind(componentOf, roomB);

        if (rootA == rootB)
            return;

        // The lower index stays the root, so the result never depends on the order of unions.
        if (rootA < rootB)
            componentOf[rootB] = rootA;
        else
            componentOf[rootA] = rootB;
    }

    /// <summary>
    ///     Where the corridor network may go around a dungeon's structural core (<see cref="Dungeon.KsCore"/>), if it
    ///         has one. Outside corridors keep a band clear around the core's edge, inside ones stay a band in from it,
    ///         so the two never share floor; a short lane straight out from each connector door crosses its band.
    ///         On a map with a belt (<see cref="Dungeon.KsSectors"/>) the same holds for every area: a corridor keeps to
    ///         its own, a band clear of every other, and lanes run straight out from gate doors too.
    /// </summary>
    private sealed class KsCorridorRegions
    {
        private readonly Dungeon _dungeon;
        private readonly KsDungeonCore? _core;
        private readonly KsDungeonSectors? _sectors;
        private readonly int _outerBand;
        private readonly int _coreBand;
        private readonly HashSet<Vector2i> _lanes = new();
        private readonly Dictionary<KsDungeonArea, Func<Vector2i, bool>> _areaForbidden = new();

        public readonly float CoreWidth;
        private readonly Func<Vector2i, bool> _outerForbidden;
        private readonly Func<Vector2i, bool> _coreForbidden;

        public KsCorridorRegions(Dungeon dungeon, KsCorridorNetworkDunGen gen)
        {
            _dungeon = dungeon;
            _core = dungeon.KsCore;
            _sectors = dungeon.KsSectors;
            CoreWidth = gen.CoreWidth ?? gen.Width;

            // A corridor's floor reaches ceil(width / 2) - 1 tiles past its path and its wall one more, so paths this
            // far from the edge leave walls a tile clear of it on each side.
            _outerBand = (int) Math.Ceiling(gen.Width / 2f) + 1;
            _coreBand = (int) Math.Ceiling(CoreWidth / 2f) + 1;

            _outerForbidden = IsOuterForbidden;
            _coreForbidden = IsCoreForbidden;

            if (_core == null)
                return;

            foreach (var connector in _core.Connectors)
            {
                for (var k = 1; k < _outerBand; k++)
                {
                    _lanes.Add(connector.OuterDoor + connector.Outward.ToIntVec() * k);
                }

                if (KsSideOf(dungeon.Rooms[connector.Room], connector.InnerDoor) is not { } innerSide)
                    continue;

                for (var k = 1; k <= _coreBand; k++)
                {
                    _lanes.Add(connector.InnerDoor + innerSide.ToIntVec() * k);
                }
            }

            if (_sectors == null)
                return;

            foreach (var gate in _sectors.Gates)
            {
                var gateRoom = dungeon.Rooms[gate.Room];

                foreach (var door in new[] { gate.DoorA, gate.DoorB })
                {
                    if (KsSideOf(gateRoom, door) is not { } side)
                        continue;

                    for (var k = 1; k < _outerBand; k++)
                    {
                        _lanes.Add(door + side.ToIntVec() * k);
                    }
                }
            }
        }

        /// <summary>
        ///     Whether a room's doors are fixed: a core connector or a gate room. Its doors spur with no length cap, and
        ///             one no corridor reaches is removed.
        /// </summary>
        public bool IsConnector(int roomIndex)
        {
            return (_core != null && _core.IsConnector(roomIndex)) || (_sectors != null && _sectors.IsGate(roomIndex));
        }

        /// <summary>
        ///     The area a room's corridors run in: <see cref="Dungeon.KsAreaOf"/> on a map with a belt, else its region
        ///         with no sector.
        /// </summary>
        public KsDungeonArea AreaOfRoom(int roomIndex)
        {
            return _sectors != null ? _dungeon.KsAreaOf(roomIndex) : new KsDungeonArea(_dungeon.KsRegionOf(roomIndex), -1);
        }

        /// <summary>
        ///     The area a corridor from this door runs in: its room's, or for a connector's or gate's door the area it
        ///         opens onto.
        /// </summary>
        public KsDungeonArea AreaOfDoor(int roomIndex, Vector2i door)
        {
            var region = _dungeon.KsRegionOf(roomIndex);

            if (region == KsDungeonRegion.Gate && _sectors != null)
            {
                foreach (var gate in _sectors.Gates)
                {
                    if (gate.Room == roomIndex)
                        return door == gate.DoorA ? gate.AreaA : gate.AreaB;
                }
            }

            if (region != KsDungeonRegion.Connector || _core == null)
                return AreaOfRoom(roomIndex);

            foreach (var connector in _core.Connectors)
            {
                if (connector.Room == roomIndex && connector.OuterDoor == door)
                    return _sectors?.AreaAt(door) ?? new KsDungeonArea(KsDungeonRegion.Outer, -1);
            }

            return KsDungeonArea.Core;
        }

        /// <summary>
        ///     What a corridor of an area may not cross. Without a belt: the core's band for the core, the outer band
        ///         for everything else.
        /// </summary>
        public Func<Vector2i, bool> ForbiddenFor(KsDungeonArea area)
        {
            if (_sectors == null)
                return area.Region == KsDungeonRegion.Core ? _coreForbidden : _outerForbidden;

            if (!_areaForbidden.TryGetValue(area, out var forbidden))
            {
                forbidden = tile => IsAreaForbidden(area, tile);
                _areaForbidden[area] = forbidden;
            }

            return forbidden;
        }

        /// <summary>
        ///     Whether a new door of a room may open onto <paramref name="outside"/>: never on a connector or gate room,
        ///         and otherwise only where its own area's corridors may go.
        /// </summary>
        public bool DoorAllowed(int roomIndex, Vector2i outside)
        {
            var region = _dungeon.KsRegionOf(roomIndex);

            if (region is KsDungeonRegion.Connector or KsDungeonRegion.Gate)
                return false;

            return !ForbiddenFor(AreaOfRoom(roomIndex))(outside);
        }

        private bool IsOuterForbidden(Vector2i tile)
        {
            return _core != null && _core.DepthOf(tile) >= -_outerBand && !_lanes.Contains(tile);
        }

        private bool IsCoreForbidden(Vector2i tile)
        {
            return _core != null && _core.DepthOf(tile) < _coreBand && !_lanes.Contains(tile);
        }

        /// <summary>
        ///     Outside its area, or a band or less from another one and not on a lane. The core's band is its own
        ///         width's, as without a belt; every other area's is the outer one.
        /// </summary>
        private bool IsAreaForbidden(KsDungeonArea area, Vector2i tile)
        {
            if (_sectors!.AreaAt(tile) != area)
                return true;

            if (_lanes.Contains(tile))
                return false;

            var band = area.Region == KsDungeonRegion.Core ? _coreBand : _outerBand;
            return _sectors.DistanceToOtherArea(tile) <= band;
        }
    }
}
