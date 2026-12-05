using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     A door corridors may start or end at: a room's entrance that is not one end of a link, the walkable piece
    ///         of the room it opens into (<see cref="KsRoomPieces"/>), and the area a corridor from it runs in
    ///         (<see cref="KsCorridorRegions.AreaOfDoor"/>).
    /// </summary>
    private readonly record struct KsCorridorDoor(int Room, int Piece, Vector2i Tile, Direction Side, KsDungeonArea Area);

    /// <summary>
    ///     A pair of corridor doors into different pieces, by index into the door list.
    /// </summary>
    private readonly record struct KsCorridorEdge(int DoorA, int DoorB, float Length);

    /// <summary>
    ///     <see cref="KsCorridorNetworkDunGen"/>
    /// </summary>
    private async Task KsPostGen(KsCorridorNetworkDunGen gen, Dungeon dungeon, HashSet<Vector2i> reservedTiles, Random random)
    {
        var state = KsCreateCorridorNetworkState(gen, dungeon, reservedTiles, random);

        KsJoinLinkedPieces(state);
        KsBuildPassageZone(state);
        KsPruneDeadDoors(state);
        KsAddExtraEntrances(state);
        KsEnsureDoorPerGroup(state);

        // 1. Corridor doors, what corridors may not cross, and where they would rather not go.

        // Adds every entrance not yet listed; returns whether there were any.
        bool CollectCorridorDoors()
        {
            var before = state.CorridorDoors.Count;

            for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
            {
                foreach (var entrance in state.Rooms[roomIndex].Entrances)
                {
                    if (state.LinkDoors.Contains(entrance) || !state.CorridorDoorTiles.Add(entrance))
                        continue;

                    var side = KsSideOf(state.Rooms[roomIndex], entrance) ??
                               (entrance + _grid.TileSizeHalfVector - state.Rooms[roomIndex].Center).ToWorldAngle().GetCardinalDir();
                    state.CorridorDoors.Add(new KsCorridorDoor(roomIndex, state.CorridorPieceOf(roomIndex, entrance), entrance, side, state.Regions.AreaOfDoor(roomIndex, entrance)));
                }
            }

            return state.CorridorDoors.Count > before;
        }

        CollectCorridorDoors();

        state.ExcludedTiles = new HashSet<Vector2i>(dungeon.RoomExteriorTiles);
        state.ExcludedTiles.UnionWith(dungeon.RoomTiles);
        state.ExcludedTiles.UnionWith(state.PassageZone);

        // As CorridorDunGen: stay off room walls unless there is no other way.

        if (state.Expansion >= 1)
        {
            foreach (var tile in dungeon.RoomExteriorTiles)
            {
                for (var x = -state.Expansion; x <= state.Expansion; x++)
                {
                    for (var y = -state.Expansion; y <= state.Expansion; y++)
                    {
                        var neighbor = tile + new Vector2i(x, y);

                        if (dungeon.RoomTiles.Contains(neighbor) ||
                            dungeon.RoomExteriorTiles.Contains(neighbor) ||
                            state.CorridorDoorTiles.Contains(neighbor))
                        {
                            continue;
                        }

                        state.DeterredTiles.Add(neighbor);
                    }
                }
            }
        }

        foreach (var door in state.CorridorDoors)
        {
            state.DeterredTiles.Remove(door.Tile + door.Side.ToIntVec());
        }

        // Corridors outside the core and inside it are built, widened and floored apart.
        float OuterCost(Vector2i tile)
        {
            return Cost(tile, state.CorridorTiles);
        }

        float CoreCost(Vector2i tile)
        {
            return Cost(tile, state.CoreCorridorTiles);
        }

        float Cost(Vector2i tile, HashSet<Vector2i> regionTiles)
        {
            var mod = 1f;

            if (regionTiles.Contains(tile))
                mod *= 0.1f;

            if (state.DeterredTiles.Contains(tile))
                mod *= 2f;

            return mod;
        }

        bool TryBuild(KsCorridorEdge edge)
        {
            var area = state.CorridorDoors[edge.DoorA].Area;
            var isCore = area.Region == KsDungeonRegion.Core;
            var regionTiles = isCore ? state.CoreCorridorTiles : state.CorridorTiles;

            if (!_dungeon.KsTryFindCorridorPath(
                    state.CorridorDoors[edge.DoorA].Tile,
                    state.CorridorDoors[edge.DoorB].Tile,
                    gen.PathLimit,
                    state.ExcludedTiles,
                    regionTiles,
                    isCore ? CoreCost : OuterCost,
                    state.Path,
                    isForbidden: state.Regions.ForbiddenFor(area)))
            {
                return false;
            }

            regionTiles.UnionWith(state.Path);
            state.AllCorridorTiles.UnionWith(state.Path);
            return true;
        }

        void Record(KsDungeonConnectionKind kind, KsCorridorEdge edge)
        {
            var doorA = state.CorridorDoors[edge.DoorA];
            var doorB = state.CorridorDoors[edge.DoorB];
            dungeon.KsConnections.Add(new KsDungeonConnection(kind, doorA.Room, doorB.Room, doorA.Tile, doorB.Tile));
        }

        // Every pair of corridor doors into different pieces, shortest first, ties broken by position.
        void BuildEdges()
        {
            state.Edges.Clear();

            for (var a = 0; a < state.CorridorDoors.Count; a++)
            {
                for (var b = a + 1; b < state.CorridorDoors.Count; b++)
                {
                    // Never between doors into one piece, and never between areas: a connector or gate room is the only
                    // way. Two doors of one room into pieces its walls divide may be joined.
                    if (state.CorridorDoors[a].Piece == state.CorridorDoors[b].Piece || state.CorridorDoors[a].Area != state.CorridorDoors[b].Area)
                        continue;

                    var (first, second) = KsTileOrder.Compare(state.CorridorDoors[a].Tile, state.CorridorDoors[b].Tile) <= 0 ? (a, b) : (b, a);
                    state.Edges.Add(new KsCorridorEdge(first, second, (state.CorridorDoors[b].Tile - state.CorridorDoors[a].Tile).Length));
                }
            }

            state.Edges.Sort((x, y) =>
            {
                var comparison = x.Length.CompareTo(y.Length);
                if (comparison != 0)
                    return comparison;

                comparison = KsTileOrder.Compare(state.CorridorDoors[x.DoorA].Tile, state.CorridorDoors[y.DoorA].Tile);
                return comparison != 0 ? comparison : KsTileOrder.Compare(state.CorridorDoors[x.DoorB].Tile, state.CorridorDoors[y.DoorB].Tile);
            });
        }

        BuildEdges();

        var builtEdges = new HashSet<(int, int)>();
        var reachedDoors = new HashSet<int>();

        // 2. Spanning tree over pieces (Kruskal): an edge that cannot be built is skipped, never two doors into one
        // piece. A piece counts while it is a room's largest or has a door: one with neither (a pocket walled in by
        // its room, a strip no side door opens into) can never be joined, and is left out as the layout leaves out
        // anything cut off.
        var counted = new bool[state.Pieces.Count];

        int CountGroups()
        {
            foreach (var door in state.CorridorDoors)
            {
                counted[door.Piece] = true;
            }

            for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
            {
                counted[state.Pieces.MainPieceOf(roomIndex)] = true;
            }

            var roots = new HashSet<int>();
            for (var piece = 0; piece < state.Pieces.Count; piece++)
            {
                if (counted[piece])
                    roots.Add(state.PieceGroups.Find(piece));
            }

            return roots.Count;
        }

        var groups = CountGroups();
        var treeEdges = 0;

        async Task<bool> JoinGroups()
        {
            foreach (var edge in state.Edges)
            {
                if (groups <= 1)
                    break;

                var pieceA = state.CorridorDoors[edge.DoorA].Piece;
                var pieceB = state.CorridorDoors[edge.DoorB].Piece;

                if (state.PieceGroups.Find(pieceA) == state.PieceGroups.Find(pieceB))
                    continue;

                await SuspendDungeon();

                if (!ValidateResume())
                    return false;

                if (!TryBuild(edge))
                    continue;

                state.PieceGroups.Union(pieceA, pieceB);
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
        // side that can take one and opens into it, and the tree is tried again for it.
        if (groups > 1)
        {
            var piecesOfGroup = new Dictionary<int, int>();
            for (var piece = 0; piece < state.Pieces.Count; piece++)
            {
                if (!counted[piece])
                    continue;

                var group = state.PieceGroups.Find(piece);
                piecesOfGroup[group] = piecesOfGroup.GetValueOrDefault(group) + 1;
            }

            var mainGroup = -1;
            foreach (var (group, count) in piecesOfGroup)
            {
                if (mainGroup == -1 || count > piecesOfGroup[mainGroup] || count == piecesOfGroup[mainGroup] && group < mainGroup)
                    mainGroup = group;
            }

            for (var piece = 0; piece < state.Pieces.Count; piece++)
            {
                if (!counted[piece] || state.PieceGroups.Find(piece) == mainGroup)
                    continue;

                var roomIndex = state.Pieces.RoomOf(piece);

                foreach (var side in KsSides)
                {
                    if (state.Pieces.PieceOfDoor(roomIndex, KsSideDoor(state.Rooms[roomIndex], side)) != piece)
                        continue;

                    KsRoomDoors(dungeon, roomIndex, state.RoomDoors);
                    KsTryAddCorridorDoor(state, roomIndex, side);
                }
            }

            var firstNew = state.CorridorDoors.Count;
            if (CollectCorridorDoors())
            {
                for (var i = firstNew; i < state.CorridorDoors.Count; i++)
                {
                    state.DeterredTiles.Remove(state.CorridorDoors[i].Tile + state.CorridorDoors[i].Side.ToIntVec());
                }

                BuildEdges();
                groups = CountGroups();

                if (!await JoinGroups())
                    return;
            }
        }

        // 3. A door the tree passes by is reached; one it missed gets a corridor of its own, or stops being a door.
        // A connector's doors are its only reason to exist: they get a corridor however far it has to go, and doors to
        // run it to if none can be reached. One that still gets none is walled like any other door to nowhere, and the
        // connector is left unjoined, for whatever uses the dungeon to turn down.
        var widened = new HashSet<Vector2i>(state.CorridorTiles);
        WidenCorridor(dungeon, gen.Width, widened);
        var widenedCore = new HashSet<Vector2i>(state.CoreCorridorTiles);
        WidenCorridor(dungeon, state.Regions.CoreWidth, widenedCore);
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
            var spur = new HashSet<Vector2i>(state.Path);
            WidenCorridor(dungeon, area.Region == KsDungeonRegion.Core ? state.Regions.CoreWidth : gen.Width, spur);
            widened.UnionWith(spur);
            return true;
        }

        for (var doorIndex = 0; doorIndex < state.CorridorDoors.Count; doorIndex++)
        {
            var door = state.CorridorDoors[doorIndex];

            if (reachedDoors.Contains(doorIndex) || widened.Contains(door.Tile + door.Side.ToIntVec()))
                continue;

            var joined = false;
            var isConnectorDoor = state.Regions.IsConnector(door.Room);

            foreach (var edge in state.Edges)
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
                for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
                {
                    if (state.Regions.AreaOfRoom(roomIndex) == door.Area)
                        regionRooms.Add(roomIndex);
                }

                regionRooms.Sort((x, y) =>
                {
                    var comparison = (state.Rooms[x].Center - door.Tile).LengthSquared().CompareTo((state.Rooms[y].Center - door.Tile).LengthSquared());
                    return comparison != 0 ? comparison : x.CompareTo(y);
                });

                foreach (var roomIndex in regionRooms)
                {
                    foreach (var side in KsSides)
                    {
                        KsRoomDoors(dungeon, roomIndex, state.RoomDoors);
                        KsTryAddCorridorDoor(state, roomIndex, side);
                    }

                    var firstNew = state.CorridorDoors.Count;
                    if (!CollectCorridorDoors())
                        continue;

                    for (var i = firstNew; i < state.CorridorDoors.Count; i++)
                    {
                        state.DeterredTiles.Remove(state.CorridorDoors[i].Tile + state.CorridorDoors[i].Side.ToIntVec());
                    }

                    BuildEdges();

                    foreach (var edge in state.Edges)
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
            state.Rooms[door.Room].Entrances.Remove(door.Tile);
            dungeon.KsDoorTiles.Remove(door.Tile);
            state.Doors.Remove(door.Tile);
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

            foreach (var edge in state.Edges)
            {
                if (loops >= loopBudget || edge.Length > gen.LoopMaxLength)
                    break;

                if (builtEdges.Contains((edge.DoorA, edge.DoorB)))
                    continue;

                var start = state.CorridorDoors[edge.DoorA].Tile;
                var end = state.CorridorDoors[edge.DoorB].Tile;

                if (removedTiles.Contains(start) || removedTiles.Contains(end))
                    continue;

                await SuspendDungeon();

                if (!ValidateResume())
                    return;

                var straight = Math.Abs(end.X - start.X) + Math.Abs(end.Y - start.Y);
                var detour = (int) Math.Ceiling(gen.LoopMinDetour * straight);

                if (KsWalkIsShorterThan(dungeon, state.AllCorridorTiles, state.Doors, start, end, detour))
                    continue;

                if (!TryBuild(edge))
                    continue;

                builtEdges.Add((edge.DoorA, edge.DoorB));
                loops++;
                Record(KsDungeonConnectionKind.Loop, edge);
            }
        }

        // 5. As CorridorDunGen from here, the core's corridors with their own width and floor.
        WidenCorridor(dungeon, gen.Width, state.CorridorTiles);
        WidenCorridor(dungeon, state.Regions.CoreWidth, state.CoreCorridorTiles);

        var setTiles = new List<(Vector2i, Tile)>();
        var tileDef = (ContentTileDefinition) _tileDefManager[gen.Tile];
        var coreTileDef = (ContentTileDefinition) _tileDefManager[gen.CoreTile ?? gen.Tile];

        foreach (var tile in state.CorridorTiles)
        {
            if (reservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(tileDef, random)));
        }

        foreach (var tile in state.CoreCorridorTiles)
        {
            if (reservedTiles.Contains(tile))
                continue;

            setTiles.Add((tile, _tile.GetVariantTile(coreTileDef, random)));
        }

        _maps.SetTiles(_gridUid, _grid, setTiles);
        dungeon.CorridorTiles.UnionWith(state.CorridorTiles);
        dungeon.CorridorTiles.UnionWith(state.CoreCorridorTiles);

        if (dungeon.KsCore is { } core)
        {
            core.CoreCorridorTiles.UnionWith(state.CoreCorridorTiles);

            // A connector is joined when a corridor runs past each of its doors.
            for (var i = 0; i < core.Connectors.Count; i++)
            {
                var connector = core.Connectors[i];
                var connectorRoom = state.Rooms[connector.Room];
                var innerSide = KsSideOf(connectorRoom, connector.InnerDoor);

                connector.Joined = state.CorridorTiles.Contains(connector.OuterDoor + connector.Outward.ToIntVec()) &&
                                   innerSide is { } side &&
                                   state.CoreCorridorTiles.Contains(connector.InnerDoor + side.ToIntVec());
                core.Connectors[i] = connector;
            }
        }

        if (dungeon.KsSectors is { } sectors)
        {
            // A gate is joined when a corridor runs past each of its doors.
            for (var i = 0; i < sectors.Gates.Count; i++)
            {
                var gate = sectors.Gates[i];
                var gateRoom = state.Rooms[gate.Room];
                gate.Joined = KsSideOf(gateRoom, gate.DoorA) is { } sideA &&
                              KsSideOf(gateRoom, gate.DoorB) is { } sideB &&
                              state.CorridorTiles.Contains(gate.DoorA + sideA.ToIntVec()) &&
                              state.CorridorTiles.Contains(gate.DoorB + sideB.ToIntVec());
                sectors.Gates[i] = gate;
            }
        }

        dungeon.Rebuild();
        BuildCorridorExterior(dungeon);
    }

    /// <summary>
    ///     The corridor network's shared state, with the dungeon's rooms indexed and split into walkable pieces.
    /// </summary>
    private KsCorridorNetworkState KsCreateCorridorNetworkState(
        KsCorridorNetworkDunGen gen,
        Dungeon dungeon,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        var roomByTile = KsRoomIndexByTile(dungeon);
        var exteriorRoomsByTile = KsExteriorRoomsByTile(dungeon);
        var regions = new KsCorridorRegions(dungeon, gen);

        var physicsQuery = _entManager.GetEntityQuery<PhysicsComponent>();
        var doorQuery = _entManager.GetEntityQuery<DoorComponent>();
        var climbableQuery = _entManager.GetEntityQuery<ClimbableComponent>();
        var pieces = new KsRoomPieces(dungeon, tile => KsTileWalkable(tile, physicsQuery, doorQuery, climbableQuery));

        return new KsCorridorNetworkState(gen, dungeon, reservedTiles, random, roomByTile, exteriorRoomsByTile, regions, pieces);
    }

    /// <summary>
    ///     Phase A. Lists both doors of every link in <see cref="KsCorridorNetworkState.LinkDoors"/> and joins the
    ///         pieces each link joins in <see cref="KsCorridorNetworkState.PieceGroups"/>. No draws.
    /// </summary>
    private static void KsJoinLinkedPieces(KsCorridorNetworkState state)
    {
        foreach (var connection in state.Dungeon.KsConnections)
        {
            if (connection.Kind != KsDungeonConnectionKind.Link)
                continue;

            state.LinkDoors.Add(connection.DoorA);
            state.LinkDoors.Add(connection.DoorB);

            if (state.Pieces.PieceOfDoor(connection.RoomA, connection.DoorA) is var pieceA and >= 0 &&
                state.Pieces.PieceOfDoor(connection.RoomB, connection.DoorB) is var pieceB and >= 0)
            {
                state.PieceGroups.Union(pieceA, pieceB);
            }
        }
    }

    /// <summary>
    ///     Phase A. Fills <see cref="KsCorridorNetworkState.PassageZone"/>: every tile within the widening plus one of
    ///         a link passage, which corridors keep clear of, so neither A* nor widening opens a passage's side walls.
    /// </summary>
    private static void KsBuildPassageZone(KsCorridorNetworkState state)
    {
        var passageClearance = Math.Max(state.Expansion, 0) + 1;

        foreach (var tile in state.Dungeon.CorridorTiles)
        {
            for (var x = -passageClearance; x <= passageClearance; x++)
            {
                for (var y = -passageClearance; y <= passageClearance; y++)
                {
                    state.PassageZone.Add(tile + new Vector2i(x, y));
                }
            }
        }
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
    ///     Whether a mob can stand on a tile, as the raid layout reads it (<c>KsRaidLayoutSystem.ClassifyTiles</c>):
    ///         nothing hard is anchored there that blocks mobs, bar doors and what can be climbed over.
    /// </summary>
    private bool KsTileWalkable(
        Vector2i tile,
        EntityQuery<PhysicsComponent> physicsQuery,
        EntityQuery<DoorComponent> doorQuery,
        EntityQuery<ClimbableComponent> climbableQuery)
    {
        var anchored = _maps.GetAnchoredEntitiesEnumerator(_gridUid, _grid, tile);

        while (anchored.MoveNext(out var anchoredUid))
        {
            if (!physicsQuery.TryComp(anchoredUid, out var physicsComponent) || !physicsComponent.CanCollide || !physicsComponent.Hard)
                continue;

            if ((physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0 &&
                !doorQuery.HasComp(anchoredUid.Value) &&
                !climbableQuery.HasComp(anchoredUid.Value))
            {
                return false;
            }
        }

        return true;
    }
}
