// KS14: added in this fork
using System.Diagnostics;
using Content.Shared.NPC;
using System.Linq;

namespace Content.Server.NPC.Pathfinding;

/// <summary>
///     Measurements of the navmesh rebuild, and the hooks its tests need.
/// </summary>
public sealed partial class PathfindingSystem
{
    /// <summary>
    ///     What the last rebuild of a grid cost, stage by stage. Read by benchmarks.
    /// </summary>
    public KsNavmeshRebuildStats KsLastRebuild;

    /// <summary>
    ///     The rebuild that has taken longest so far.
    /// </summary>
    public KsNavmeshRebuildStats KsWorstRebuild;

    /// <summary>
    ///     The longest a single tick's path searches have taken, all of them together.
    /// </summary>
    public TimeSpan KsWorstSearchPass;

    /// <summary>
    ///     <see cref="PathPoly.IsEquivalent"/> for a poly just built: its grid, chunk and tile are the old one's.
    /// </summary>
    private static bool KsIsEquivalent(PathPoly existing, KsBufferedPoly built)
    {
        return existing.Data.IsEquivalent(built.Data) && existing.Box.Equals(built.Box);
    }

    /// <summary>
    ///     Throws away a tile's polys and puts the ones just built in their place.
    /// </summary>
    private void KsReplaceTile(GridPathfindingChunk chunk, EntityUid gridUid, int tile, List<PathPoly> polys)
    {
        ClearTilePolys(polys);

        foreach (var built in chunk.BufferPolygons[tile])
        {
            // By reference: no set holds two polys that are equal, and comparing them by value is slow.
            var neighbors = new HashSet<PathPoly>(ReferenceEqualityComparer.Instance);
            polys.Add(new PathPoly(gridUid, chunk.Origin, (byte) tile, built.Box, built.Data, neighbors));
        }
    }

    private void KsRecordRebuild(int chunks, long start, long collected, long built, long cleared, long linked)
    {
        var end = Stopwatch.GetTimestamp();

        KsLastRebuild = new KsNavmeshRebuildStats(
            chunks,
            Stopwatch.GetElapsedTime(start, collected),
            Stopwatch.GetElapsedTime(collected, built),
            Stopwatch.GetElapsedTime(built, cleared),
            Stopwatch.GetElapsedTime(cleared, linked),
            Stopwatch.GetElapsedTime(linked, end));

        if (KsLastRebuild.Total > KsWorstRebuild.Total)
            KsWorstRebuild = KsLastRebuild;
    }

    /// <summary>
    ///     Lets the next update rebuild a grid's dirty chunks, whatever is left of the cooldown. For benchmarks and tests.
    /// </summary>
    public void KsMakeRebuildDue(EntityUid gridUid)
    {
        Comp<GridPathfindingComponent>(gridUid).NextUpdate = TimeSpan.Zero;
    }

    /// <summary>
    ///     Throws a grid's navmesh away, so that the next update builds it from nothing. For tests, which compare that
    ///         with the navmesh the grid got to by being rebuilt change by change.
    /// </summary>
    internal void KsForgetNavmesh(Entity<GridPathfindingComponent> grid)
    {
        foreach (var (origin, chunk) in grid.Comp.Chunks)
        {
            foreach (var tilePolys in chunk.Polygons)
            {
                ClearTilePolys(tilePolys);
            }

            chunk.PortalPolys.Clear();
            chunk.KsAbstractions = null;
            grid.Comp.DirtyChunks.Add(origin);
        }

        grid.Comp.NextUpdate = TimeSpan.Zero;
    }

    /// <summary>
    ///     Whether every coarse map the grid's chunks hold is what would be built from the chunk as it is now. For tests.
    /// </summary>
    internal bool KsAbstractionsAreCurrent(Entity<GridPathfindingComponent> grid)
    {
        foreach (var (origin, chunk) in grid.Comp.Chunks)
        {
            foreach (var kept in chunk.KsAbstractions ?? [])
            {
                var fresh = BuildAbstraction(chunk, new Content.Server._KS14.NPC.Pathfinding.PathChunkKey(grid.Owner, origin), kept.Profile);

                if (fresh.Regions.Count != kept.Regions.Count || fresh.RegionOf.Count != kept.RegionOf.Count)
                    return false;

                for (var i = 0; i < fresh.Regions.Count; i++)
                {
                    var freshRegion = fresh.Regions[i];
                    var keptRegion = kept.Regions[i];

                    if (!freshRegion.Polys.SequenceEqual(keptRegion.Polys, ReferenceEqualityComparer.Instance) ||
                        !freshRegion.Modifiers.SequenceEqual(keptRegion.Modifiers) ||
                        freshRegion.Clusters.Count != keptRegion.Clusters.Count)
                        return false;

                    for (var j = 0; j < freshRegion.Clusters.Count; j++)
                    {
                        if (!freshRegion.Clusters[j].DistanceTo.SequenceEqual(keptRegion.Clusters[j].DistanceTo))
                            return false;
                    }
                }
            }
        }

        return true;
    }
}

/// <summary>
///     A poly as just built from a tile, before it is known whether the tile's polys changed.
/// </summary>
internal readonly record struct KsBufferedPoly(Box2 Box, PathfindingData Data);

/// <summary>
///     The time one rebuild of one grid's dirty chunks took, by stage.
/// </summary>
public readonly record struct KsNavmeshRebuildStats(
    int Chunks,
    TimeSpan Collect,
    TimeSpan Breadcrumbs,
    TimeSpan Clear,
    TimeSpan Navmesh,
    TimeSpan Finish)
{
    public TimeSpan Total => Collect + Breadcrumbs + Clear + Navmesh + Finish;
}
