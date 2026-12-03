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
    ///     A door corridors may start or end at: a room's entrance that is not one end of a link.
    /// </summary>
    private readonly record struct KsCorridorDoor(int Room, Vector2i Tile, Direction Side);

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

                KsTryAddCorridorDoor(dungeon, roomIndex, side, roomByTile, exteriorRoomsByTile, passageZone, reservedTiles, doors, roomDoors);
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

                if (KsTryAddCorridorDoor(dungeon, roomIndex, side, roomByTile, exteriorRoomsByTile, passageZone, reservedTiles, doors, roomDoors))
                {
                    groupHasDoor.Add(group);
                    break;
                }
            }
        }

        // 1. Corridor doors, what corridors may not cross, and where they would rather not go.
        var corridorDoors = new List<KsCorridorDoor>();
        var corridorDoorTiles = new HashSet<Vector2i>();

        for (var roomIndex = 0; roomIndex < rooms.Count; roomIndex++)
        {
            foreach (var entrance in rooms[roomIndex].Entrances)
            {
                if (linkDoors.Contains(entrance) || !corridorDoorTiles.Add(entrance))
                    continue;

                var side = KsSideOf(rooms[roomIndex], entrance) ??
                           (entrance + _grid.TileSizeHalfVector - rooms[roomIndex].Center).ToWorldAngle().GetCardinalDir();
                corridorDoors.Add(new KsCorridorDoor(roomIndex, entrance, side));
            }
        }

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

        var corridorTiles = new HashSet<Vector2i>();
        var path = new List<Vector2i>();

        float Cost(Vector2i tile)
        {
            var mod = 1f;

            if (corridorTiles.Contains(tile))
                mod *= 0.1f;

            if (deterredTiles.Contains(tile))
                mod *= 2f;

            return mod;
        }

        bool TryBuild(KsCorridorEdge edge)
        {
            if (!_dungeon.KsTryFindCorridorPath(
                    corridorDoors[edge.DoorA].Tile,
                    corridorDoors[edge.DoorB].Tile,
                    gen.PathLimit,
                    excludedTiles,
                    corridorTiles,
                    Cost,
                    path))
            {
                return false;
            }

            corridorTiles.UnionWith(path);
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

        for (var a = 0; a < corridorDoors.Count; a++)
        {
            for (var b = a + 1; b < corridorDoors.Count; b++)
            {
                if (corridorDoors[a].Room == corridorDoors[b].Room)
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
                return;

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

        // 3. A door the tree passes by is reached; one it missed gets a corridor of its own, or stops being a door.
        var widened = new HashSet<Vector2i>(corridorTiles);
        WidenCorridor(dungeon, gen.Width, widened);
        var removedDoors = new List<KsCorridorDoor>();

        for (var doorIndex = 0; doorIndex < corridorDoors.Count; doorIndex++)
        {
            var door = corridorDoors[doorIndex];

            if (reachedDoors.Contains(doorIndex) || widened.Contains(door.Tile + door.Side.ToIntVec()))
                continue;

            var joined = false;

            foreach (var edge in edges)
            {
                if (edge.Length > gen.LoopMaxLength)
                    break;

                if (edge.DoorA != doorIndex && edge.DoorB != doorIndex)
                    continue;

                await SuspendDungeon();

                if (!ValidateResume())
                    return;

                if (!TryBuild(edge))
                    continue;

                builtEdges.Add((edge.DoorA, edge.DoorB));
                reachedDoors.Add(edge.DoorA);
                reachedDoors.Add(edge.DoorB);
                Record(KsDungeonConnectionKind.Spur, edge);

                // Later doors this spur passes by are reached too.
                var spur = new HashSet<Vector2i>(path);
                WidenCorridor(dungeon, gen.Width, spur);
                widened.UnionWith(spur);

                joined = true;
                break;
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

                if (KsWalkIsShorterThan(dungeon, corridorTiles, doors, start, end, detour))
                    continue;

                if (!TryBuild(edge))
                    continue;

                builtEdges.Add((edge.DoorA, edge.DoorB));
                loops++;
                Record(KsDungeonConnectionKind.Loop, edge);
            }
        }

        // 5. As CorridorDunGen from here.
        WidenCorridor(dungeon, gen.Width, corridorTiles);

        var setTiles = new List<(Vector2i, Tile)>();
        var tileDef = (ContentTileDefinition) _tileDefManager[gen.Tile];

        foreach (var tile in corridorTiles)
        {
            if (reservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(tileDef, random)));
        }

        _maps.SetTiles(_gridUid, _grid, setTiles);
        dungeon.CorridorTiles.UnionWith(corridorTiles);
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
        List<Vector2i> roomDoors)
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
}
