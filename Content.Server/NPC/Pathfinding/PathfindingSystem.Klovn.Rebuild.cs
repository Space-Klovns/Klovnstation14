// KS14: added in this fork
using System.Diagnostics;
using Content.Shared.NPC;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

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
        chunk.KsReplacedTiles |= 1UL << tile;

        foreach (var built in chunk.BufferPolygons[tile])
        {
            // By reference: no set holds two polys that are equal, and comparing them by value is slow.
            var neighbors = new HashSet<PathPoly>(ReferenceEqualityComparer.Instance);
            polys.Add(new PathPoly(gridUid, chunk.Origin, (byte) tile, built.Box, built.Data, neighbors));
        }
    }

    /// <summary>
    ///     Links the rebuilt chunks' polys to those they touch.
    /// </summary>
    private void KsLinkChunks(GridPathfindingChunk[] dirt, Entity<GridPathfindingComponent> pathfinding, ParallelOptions options)
    {
        const int division = 4;

        // Safe in parallel as long as no two chunks of one pass touch: every other one each way, in four passes.
        for (var pass = 0; pass < division; pass++)
        {
            var currentPass = pass;

            Parallel.For(0, dirt.Length, options, i =>
            {
                var chunk = dirt[i];

                if (Math.Abs(chunk.Origin.X % 2) * 2 + Math.Abs(chunk.Origin.Y % 2) == currentPass)
                    BuildNavmesh(chunk, pathfinding);
            });
        }

        // Only once every chunk is linked: until then each reads its neighbours'. Left as they were if linking threw,
        //      so that the next rebuild links those tiles again.
        var wrapSize = KsGetWrapSize(pathfinding.Owner);

        foreach (var chunk in dirt)
        {
            chunk.KsReplacedTiles = 0;
            chunk.KsLinkedWrapSize = wrapSize;
        }
    }

    /// <summary>
    ///     A bit for each tile of <paramref name="chunk"/> that needs linking: one whose own polys, or those of a tile
    ///         beside it, were replaced. Two polys that both survived a rebuild were linked when the newer was made.
    /// </summary>
    /// <remarks>
    ///     A tile's bit is <c>x * ChunkSize + y</c>, so a byte is a column: up and down a bit, left and right a byte.
    /// </remarks>
    private static ulong KsGetTilesToLink(GridPathfindingChunk chunk, in KsNeighborChunks neighbors, Vector2 wrapSize)
    {
        const ulong bottomRow = 0x0101010101010101;
        const ulong topRow = 0x8080808080808080;

        var own = KsGetReplacedTiles(chunk, wrapSize);

        return own
               | (own << ChunkSize)
               | (own >> ChunkSize)
               | ((own << 1) & ~bottomRow)
               | ((own >> 1) & ~topRow)
               | (KsGetReplacedTiles(neighbors.Left, wrapSize) >> (ChunkSize * (ChunkSize - 1)))
               | (KsGetReplacedTiles(neighbors.Right, wrapSize) << (ChunkSize * (ChunkSize - 1)))
               | ((KsGetReplacedTiles(neighbors.Bottom, wrapSize) >> (ChunkSize - 1)) & bottomRow)
               | ((KsGetReplacedTiles(neighbors.Top, wrapSize) << (ChunkSize - 1)) & topRow);
    }

    /// <summary>
    ///     A chunk linked with another wrap size than the grid's now counts as replaced all over: tiles that did not
    ///         change may touch across the seam where they did not before.
    /// </summary>
    private static ulong KsGetReplacedTiles(GridPathfindingChunk? chunk, Vector2 wrapSize)
    {
        if (chunk == null)
            return 0;

        return chunk.KsLinkedWrapSize == wrapSize ? chunk.KsReplacedTiles : ulong.MaxValue;
    }

    /// <summary>
    ///     The polys of the tile at <paramref name="x"/>, <paramref name="y"/> of a chunk, which may be one past its
    ///         edge, in the chunk next to it; null if there is none there.
    /// </summary>
    private List<PathPoly>? KsGetNeighborTile(List<PathPoly>[] chunkPolys, in KsNeighborChunks neighbors, int x, int y, out Vector2 shift)
    {
        shift = Vector2.Zero;

        if (x < 0)
        {
            shift = neighbors.LeftShift;
            return neighbors.Left?.Polygons[GetIndex(ChunkSize - 1, y)];
        }

        if (y < 0)
        {
            shift = neighbors.BottomShift;
            return neighbors.Bottom?.Polygons[GetIndex(x, ChunkSize - 1)];
        }

        if (x >= ChunkSize)
        {
            shift = neighbors.RightShift;
            return neighbors.Right?.Polygons[GetIndex(0, y)];
        }

        if (y >= ChunkSize)
        {
            shift = neighbors.TopShift;
            return neighbors.Top?.Polygons[GetIndex(x, 0)];
        }

        return chunkPolys[GetIndex(x, y)];
    }

    private readonly record struct KsNeighborChunks(
        GridPathfindingChunk? Left,
        GridPathfindingChunk? Bottom,
        GridPathfindingChunk? Right,
        GridPathfindingChunk? Top,
        Vector2 LeftShift,
        Vector2 BottomShift,
        Vector2 RightShift,
        Vector2 TopShift);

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
