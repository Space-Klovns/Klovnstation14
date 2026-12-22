using Content.Server.Spawners.Components;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Pinpointer;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.SpawnPicker;

/// <summary>
/// Works out which floor tiles of a grid can be walked to without getting through a wall or a secure door.
/// </summary>
public sealed partial class KsSpawnReachableSystem : EntitySystem
{
    [Dependency] private AccessReaderSystem _accessReaderSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    [Dependency] private EntityQuery<NavMapComponent> _navMapQuery = default!;

    private static readonly Vector2i[] Neighbours = [Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right];

    /// <summary>
    /// The floor of a grid, split by whether it can be reached from where late joiners appear, or from the largest
    /// open area if nobody appears on the grid.
    /// </summary>
    /// <param name="grid">The grid.</param>
    /// <param name="secureAccess">The access levels that make a door secure.</param>
    /// <param name="floor">Every tile that is neither missing nor space.</param>
    /// <returns>The floor tiles that can be reached.</returns>
    public HashSet<Vector2i> GetReachable(
        Entity<MapGridComponent> grid,
        HashSet<ProtoId<AccessLevelPrototype>> secureAccess,
        out HashSet<Vector2i> floor)
    {
        floor = new HashSet<Vector2i>();
        foreach (var tileRef in _mapSystem.GetAllTiles(grid.Owner, grid.Comp))
        {
            if (!_turfSystem.IsSpace(tileRef))
                floor.Add(tileRef.GridIndices);
        }

        var open = new HashSet<Vector2i>(floor);
        RemoveWalls(grid, open);
        RemoveSecureDoors(grid, secureAccess, open);

        var reached = new HashSet<Vector2i>();
        var query = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out _, out var spawnPointComponent, out var transformComponent))
        {
            if (spawnPointComponent.SpawnType != SpawnPointType.LateJoin || transformComponent.GridUid != grid.Owner)
                continue;

            Fill(open, _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates), reached);
        }

        return reached.Count > 0 ? reached : GetLargestArea(open);
    }

    // Directional windows leave the rest of their tile walkable, so only a tile walled on every side is closed.
    private void RemoveWalls(Entity<MapGridComponent> grid, HashSet<Vector2i> open)
    {
        if (!_navMapQuery.TryComp(grid, out var navMapComponent))
            return;

        open.RemoveWhere(tile =>
        {
            var chunkIndices = SharedMapSystem.GetChunkIndices(tile, SharedNavMapSystem.ChunkSize);
            if (!navMapComponent.Chunks.TryGetValue(chunkIndices, out var chunk))
                return false;

            var relative = SharedMapSystem.GetChunkRelative(tile, SharedNavMapSystem.ChunkSize);
            var data = chunk.TileData[SharedNavMapSystem.GetTileIndex(relative)];
            return (data & SharedNavMapSystem.WallMask) == SharedNavMapSystem.WallMask;
        });
    }

    private void RemoveSecureDoors(
        Entity<MapGridComponent> grid,
        HashSet<ProtoId<AccessLevelPrototype>> secureAccess,
        HashSet<Vector2i> open)
    {
        var query = EntityQueryEnumerator<DoorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner && transformComponent.Anchored && IsSecure(uid, secureAccess))
                open.Remove(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates));
        }
    }

    private bool IsSecure(EntityUid doorUid, HashSet<ProtoId<AccessLevelPrototype>> secureAccess)
    {
        if (!_accessReaderSystem.GetMainAccessReader(doorUid, out var reader))
            return false;

        AccessReaderComponent readerComponent = reader.Value.Comp;
        if (!readerComponent.Enabled || readerComponent.AccessLists.Count == 0)
            return false;

        foreach (var accessList in readerComponent.AccessLists)
        {
            if (!accessList.Overlaps(secureAccess))
                return false;
        }

        return true;
    }

    private static void Fill(HashSet<Vector2i> open, Vector2i start, HashSet<Vector2i> reached)
    {
        if (!open.Contains(start) || !reached.Add(start))
            return;

        var pending = new Stack<Vector2i>();
        pending.Push(start);
        while (pending.TryPop(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (open.Contains(next) && reached.Add(next))
                    pending.Push(next);
            }
        }
    }

    private static HashSet<Vector2i> GetLargestArea(HashSet<Vector2i> open)
    {
        var largest = new HashSet<Vector2i>();
        var seen = new HashSet<Vector2i>();
        foreach (var tile in open)
        {
            if (seen.Contains(tile))
                continue;

            var area = new HashSet<Vector2i>();
            Fill(open, tile, area);
            seen.UnionWith(area);
            if (area.Count > largest.Count)
                largest = area;
        }

        return largest;
    }
}
