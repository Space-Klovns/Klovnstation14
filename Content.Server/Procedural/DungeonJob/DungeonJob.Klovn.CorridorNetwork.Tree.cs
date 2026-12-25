using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Phase E, after the first <see cref="KsCollectCorridorDoors"/>. Fills
    ///         <see cref="KsCorridorNetworkState.ExcludedTiles"/> (rooms, their walls, the passage zone) and
    ///         <see cref="KsCorridorNetworkState.DeterredTiles"/>: as CorridorDunGen, corridors stay off room walls
    ///         unless there is no other way, bar the tile just outside each corridor door collected so far.
    /// </summary>
    private static void KsBuildCorridorBounds(KsCorridorNetworkState state)
    {
        var dungeon = state.Dungeon;
        state.ExcludedTiles = new HashSet<Vector2i>(dungeon.RoomExteriorTiles);
        state.ExcludedTiles.UnionWith(dungeon.RoomTiles);
        state.ExcludedTiles.UnionWith(state.PassageZone);

        if (state.Expansion >= 1)
        {
            foreach (var tile in dungeon.RoomExteriorTiles)
            {
                KsDeterAroundWall(state, tile);
            }
        }

        foreach (var door in state.CorridorDoors)
        {
            state.DeterredTiles.Remove(door.Tile + door.Side.ToIntVec());
        }
    }

    /// <summary>
    ///     Deters every tile within the widening of one room wall tile that is not a room's, a wall or a corridor
    ///         door.
    /// </summary>
    private static void KsDeterAroundWall(KsCorridorNetworkState state, Vector2i wallTile)
    {
        var dungeon = state.Dungeon;

        for (var x = -state.Expansion; x <= state.Expansion; x++)
        {
            for (var y = -state.Expansion; y <= state.Expansion; y++)
            {
                var neighbor = wallTile + new Vector2i(x, y);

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

    /// <summary>
    ///     Phase F. What a step onto a tile costs a corridor of one region: <see cref="KsCorridorNetworkDunGen.ReuseCostFactor"/> on that
    ///         region's corridors built so far, <see cref="KsCorridorNetworkDunGen.WallHugCostFactor"/> on a deterred tile.
    /// </summary>
    private static float KsCorridorCost(KsCorridorNetworkState state, Vector2i tile, HashSet<Vector2i> regionTiles)
    {
        var mod = 1f;

        if (regionTiles.Contains(tile))
            mod *= state.Gen.ReuseCostFactor;

        if (state.DeterredTiles.Contains(tile))
            mod *= state.Gen.WallHugCostFactor;

        return mod;
    }

    /// <summary>
    ///     Phase F. Finds a path for an edge in its first door's area and, if there is one, adds it to that region's
    ///         corridor tiles and <see cref="KsCorridorNetworkState.AllCorridorTiles"/>; the path stays in
    ///         <see cref="KsCorridorNetworkState.Path"/> until the next try. Corridors outside the core and inside it
    ///         are built, widened and floored apart.
    /// </summary>
    private bool KsTryBuildCorridor(KsCorridorNetworkState state, KsCorridorEdge edge)
    {
        var area = state.CorridorDoors[edge.DoorA].Area;
        var isCore = area.Region == KsDungeonRegion.Core;
        var regionTiles = isCore ? state.CoreCorridorTiles : state.CorridorTiles;

        if (!_dungeon.KsTryFindCorridorPath(
                state.CorridorDoors[edge.DoorA].Tile,
                state.CorridorDoors[edge.DoorB].Tile,
                state.Gen.PathLimit,
                state.ExcludedTiles,
                regionTiles,
                tile => KsCorridorCost(state, tile, regionTiles),
                state.Path,
                isForbidden: state.Regions.ForbiddenFor(area)))
        {
            return false;
        }

        KsAddCorridorPath(state, area);
        return true;
    }

    /// <summary>
    ///     Adds <see cref="KsCorridorNetworkState.Path"/> to the corridor tiles of its area's region and to
    ///         <see cref="KsCorridorNetworkState.AllCorridorTiles"/>.
    /// </summary>
    private static void KsAddCorridorPath(KsCorridorNetworkState state, KsDungeonArea area)
    {
        var regionTiles = area.Region == KsDungeonRegion.Core ? state.CoreCorridorTiles : state.CorridorTiles;
        regionTiles.UnionWith(state.Path);
        state.AllCorridorTiles.UnionWith(state.Path);
    }

    /// <summary>
    ///     Phase F. Records a built edge as a connection of the dungeon.
    /// </summary>
    private static void KsRecordConnection(KsCorridorNetworkState state, KsDungeonConnectionKind kind, KsCorridorEdge edge)
    {
        var doorA = state.CorridorDoors[edge.DoorA];
        var doorB = state.CorridorDoors[edge.DoorB];
        state.Dungeon.KsConnections.Add(new KsDungeonConnection(kind, doorA.Room, doorB.Room, doorA.Tile, doorB.Tile));
    }

    /// <summary>
    ///     Phase G, rerun whenever doors are added. Refills <see cref="KsCorridorNetworkState.Edges"/> with every pair
    ///         of corridor doors into different pieces of one area, shortest first, ties broken by position. Never
    ///         between doors into one piece, and never between areas: a connector or gate room is the only way. Two
    ///         doors of one room into pieces its walls divide may be joined.
    /// </summary>
    private static void KsBuildCorridorEdges(KsCorridorNetworkState state)
    {
        var doors = state.CorridorDoors;
        state.Edges.Clear();

        for (var a = 0; a < doors.Count; a++)
        {
            for (var b = a + 1; b < doors.Count; b++)
            {
                if (doors[a].Piece == doors[b].Piece || doors[a].Area != doors[b].Area)
                    continue;

                var (first, second) = KsTileOrder.Compare(doors[a].Tile, doors[b].Tile) <= 0 ? (a, b) : (b, a);
                state.Edges.Add(new KsCorridorEdge(first, second, (doors[b].Tile - doors[a].Tile).Length));
            }
        }

        state.Edges.Sort((x, y) =>
        {
            var comparison = x.Length.CompareTo(y.Length);
            if (comparison != 0)
                return comparison;

            comparison = KsTileOrder.Compare(doors[x.DoorA].Tile, doors[y.DoorA].Tile);
            return comparison != 0 ? comparison : KsTileOrder.Compare(doors[x.DoorB].Tile, doors[y.DoorB].Tile);
        });
    }

    /// <summary>
    ///     Phase H. A spanning tree over pieces (Kruskal): an edge that cannot be built is skipped, never two doors
    ///         into one piece. A piece counts while it is a room's largest or has a door: one with neither (a pocket
    ///         walled in by its room, a strip no side door opens into) can never be joined, and is left out as the
    ///         layout leaves out anything cut off. Then the groups still apart get a retry
    ///         (<see cref="KsRetryBoxedInGroups"/>). Establishes <see cref="KsCorridorNetworkState.TreeEdges"/>,
    ///         <see cref="KsCorridorNetworkState.BuiltEdges"/> and <see cref="KsCorridorNetworkState.ReachedDoors"/>
    ///         for the spurs and loops. Returns false if the job was cancelled.
    /// </summary>
    private async Task<bool> KsBuildSpanningTree(KsCorridorNetworkState state)
    {
        state.Groups = KsCountGroups(state);

        if (!await KsJoinGroups(state))
            return false;

        if (state.Groups <= 1)
            return true;

        return await KsRetryBoxedInGroups(state);
    }

    /// <summary>
    ///     Phase H. Marks every piece the tree must join in <see cref="KsCorridorNetworkState.CountedPieces"/> (once
    ///         counted, always counted) and returns how many groups they fall into.
    /// </summary>
    private static int KsCountGroups(KsCorridorNetworkState state)
    {
        foreach (var door in state.CorridorDoors)
        {
            state.CountedPieces[door.Piece] = true;
        }

        for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
        {
            state.CountedPieces[state.Pieces.MainPieceOf(roomIndex)] = true;
        }

        var roots = new HashSet<int>();
        for (var piece = 0; piece < state.Pieces.Count; piece++)
        {
            if (state.CountedPieces[piece])
                roots.Add(state.PieceGroups.Find(piece));
        }

        return roots.Count;
    }

    /// <summary>
    ///     Phase H. Builds the edges, shortest first, whose pieces are in different groups until one group is left
    ///         or the edges run out, suspending the job before each try. Returns false if the job was cancelled.
    /// </summary>
    private async Task<bool> KsJoinGroups(KsCorridorNetworkState state)
    {
        foreach (var edge in state.Edges)
        {
            if (state.Groups <= 1)
                break;

            var pieceA = state.CorridorDoors[edge.DoorA].Piece;
            var pieceB = state.CorridorDoors[edge.DoorB].Piece;

            if (state.PieceGroups.Find(pieceA) == state.PieceGroups.Find(pieceB))
                continue;

            await SuspendDungeon();

            if (!ValidateResume())
                return false;

            if (!KsTryBuildCorridor(state, edge))
                continue;

            state.PieceGroups.Union(pieceA, pieceB);
            state.Groups--;
            state.TreeEdges++;
            state.BuiltEdges.Add((edge.DoorA, edge.DoorB));
            state.ReachedDoors.Add(edge.DoorA);
            state.ReachedDoors.Add(edge.DoorB);
            KsRecordConnection(state, KsDungeonConnectionKind.Corridor, edge);
        }

        return true;
    }

    /// <summary>
    ///     Phase H. A group whose doors no corridor could reach (its space boxed in by walls and passages) gets a door
    ///         on every side that can take one and opens into it, and the tree is tried again for it. Returns false
    ///         if the job was cancelled.
    /// </summary>
    private async Task<bool> KsRetryBoxedInGroups(KsCorridorNetworkState state)
    {
        var mainGroup = KsLargestGroup(state);

        for (var piece = 0; piece < state.Pieces.Count; piece++)
        {
            if (!state.CountedPieces[piece] || state.PieceGroups.Find(piece) == mainGroup)
                continue;

            KsTryAddDoorIntoPiece(state, piece, stopAtFirst: false);
        }

        if (KsCollectNewCorridorDoors(state) < 0)
            return true;

        KsBuildCorridorEdges(state);
        state.Groups = KsCountGroups(state);
        return await KsJoinGroups(state);
    }

    /// <summary>
    ///     The group with the most counted pieces, ties to the lowest root.
    /// </summary>
    private static int KsLargestGroup(KsCorridorNetworkState state)
    {
        var piecesOfGroup = new Dictionary<int, int>();
        for (var piece = 0; piece < state.Pieces.Count; piece++)
        {
            if (!state.CountedPieces[piece])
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

        return mainGroup;
    }
}
