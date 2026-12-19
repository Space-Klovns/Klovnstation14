using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Phase J. Loops where the walk they replace is long, up to a share of the tree's size: the edges not built
    ///         yet, shortest first up to the loop length, between doors still there. Adds to
    ///         <see cref="KsCorridorNetworkState.CorridorTiles"/> and <see cref="KsCorridorNetworkState.CoreCorridorTiles"/>,
    ///         which are final after this. Returns false if the job was cancelled.
    /// </summary>
    private async Task<bool> KsAddLoops(KsCorridorNetworkState state)
    {
        var loopBudget = (int) Math.Floor(state.Gen.LoopFraction * state.TreeEdges + 0.5f);
        var loops = 0;

        if (loopBudget <= 0)
            return true;

        var removedTiles = new HashSet<Vector2i>();
        foreach (var door in state.RemovedDoors)
        {
            removedTiles.Add(door.Tile);
        }

        foreach (var edge in state.Edges)
        {
            if (loops >= loopBudget || edge.Length > state.Gen.LoopMaxLength)
                break;

            if (state.BuiltEdges.Contains((edge.DoorA, edge.DoorB)))
                continue;

            if (removedTiles.Contains(state.CorridorDoors[edge.DoorA].Tile) || removedTiles.Contains(state.CorridorDoors[edge.DoorB].Tile))
                continue;

            await SuspendDungeon();

            if (!ValidateResume())
                return false;

            if (!KsLoopSavesWalk(state, edge) || !KsTryBuildCorridor(state, edge))
                continue;

            state.BuiltEdges.Add((edge.DoorA, edge.DoorB));
            loops++;
            KsRecordConnection(state, KsDungeonConnectionKind.Loop, edge);
        }

        return true;
    }

    /// <summary>
    ///     Phase J. Whether the walk between an edge's doors over the floor laid so far is at least
    ///         <see cref="KsCorridorNetworkDunGen.LoopMinDetour"/> times their straight distance.
    /// </summary>
    private static bool KsLoopSavesWalk(KsCorridorNetworkState state, KsCorridorEdge edge)
    {
        var start = state.CorridorDoors[edge.DoorA].Tile;
        var end = state.CorridorDoors[edge.DoorB].Tile;
        var straight = Math.Abs(end.X - start.X) + Math.Abs(end.Y - start.Y);
        var detour = (int) Math.Ceiling(state.Gen.LoopMinDetour * straight);

        return !KsWalkIsShorterThan(state.Dungeon, state.AllCorridorTiles, state.Doors, start, end, detour);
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
}
