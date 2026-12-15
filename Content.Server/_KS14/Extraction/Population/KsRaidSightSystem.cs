using System.Numerics;
using Content.Shared.Examine;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     Whether a tile of a raid map is in view of, or close to, a set of watchers (the contractors): for what is
///         brought onto the map unseen, the response force and the reinforcements.
/// </summary>
/// <remarks>
///     A watcher is its uid and its position in the grid's own frame.
/// </remarks>
public sealed partial class KsRaidSightSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private ExamineSystemShared _examineSystem = default!;

    /// <summary>
    ///     Whether any watcher within <paramref name="sightRange"/> has an unoccluded line to the tile.
    /// </summary>
    public bool IsSeen(Entity<MapGridComponent> grid, Vector2i tile, List<(EntityUid Uid, Vector2 Position)> watchers, float sightRange)
    {
        var tileCoordinates = _transformSystem.ToMapCoordinates(_mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
        foreach (var (watcherUid, _) in watchers)
        {
            if (_examineSystem.InRangeUnOccluded(watcherUid, tileCoordinates, sightRange))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     <see cref="IsSeen(Entity{MapGridComponent}, Vector2i, List{ValueTuple{EntityUid, Vector2}}, float)"/>,
    ///         answered once per tile and sight range for as long as <paramref name="cache"/> is kept.
    /// </summary>
    public bool IsSeen(
        Entity<MapGridComponent> grid,
        Vector2i tile,
        List<(EntityUid Uid, Vector2 Position)> watchers,
        float sightRange,
        KsRaidSightCache cache)
    {
        if (!cache.TryGet(tile, sightRange, out var seen))
        {
            seen = IsSeen(grid, tile, watchers, sightRange);
            cache.Set(tile, sightRange, seen);
        }

        return seen;
    }

    /// <summary>
    ///     Whether every watcher is at least <paramref name="clearance"/> from the tile (sight ignored).
    /// </summary>
    public bool IsClear(Entity<MapGridComponent> grid, Vector2i tile, List<(EntityUid Uid, Vector2 Position)> watchers, float clearance)
    {
        var tilePosition = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile).Position;
        foreach (var (_, position) in watchers)
        {
            if (Vector2.Distance(position, tilePosition) < clearance)
                return false;
        }

        return true;
    }
}
