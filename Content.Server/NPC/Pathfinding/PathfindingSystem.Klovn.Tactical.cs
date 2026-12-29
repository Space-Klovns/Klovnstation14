// KS14: added in this fork
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Dangers;
using Content.Server._KS14.NPC.Pathfinding;
using Microsoft.Extensions.ObjectPool;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Utility;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    // Picking candidates out of a finished flood. The flood's own state comes from the shared search pools, see
    //      PathfindingSystem.Klovn.Pools.cs.
    private readonly ObjectPool<List<PathPoly>> _tacticalTilePolyPool =
        new DefaultObjectPool<List<PathPoly>>(new ListPolicy<PathPoly>(), SearchPoolSize);

    private readonly ObjectPool<HashSet<(EntityUid, Vector2i, byte)>> _tacticalSeenTilePool =
        new DefaultObjectPool<HashSet<(EntityUid, Vector2i, byte)>>(new SetPolicy<(EntityUid, Vector2i, byte)>(), SearchPoolSize);

    /// <summary>
    /// Flood-fills the poly graph from <paramref name="reference"/> out to <paramref name="maxRange"/>,
    /// returning up to <paramref name="maxCandidates"/> reachable <see cref="PathPoly"/> nodes for tactical
    /// position scoring (camping/retreat/advance). Unlike <see cref="GetRandomPath"/>, this does not
    /// reconstruct a route - callers only need candidate endpoints.
    /// </summary>
    /// <param name="walks">If given, filled with how far the flood walked to reach each candidate, in tiles, one to one with
    /// the result: not the straight line, which a wall can make much shorter.</param>
    public async Task<List<PathPoly>> GetTacticalCandidates(
        EntityUid entity,
        EntityCoordinates reference,
        float maxRange,
        int maxCandidates,
        CancellationToken cancelToken,
        PathFlags flags = PathFlags.None,
        List<float>? walks = null)
    {
        var layer = 0;
        var mask = 0;

        if (TryComp<FixturesComponent>(entity, out var fixtures))
        {
            (layer, mask) = _physics.GetHardCollision(entity, fixtures);
        }

        // Not past a door it cannot get through, as its path would not go: offered a spot there, it would find no way to
        //      it, or a far longer one, and pick the same spot again.
        var request = WithAvoidedDangers(new TacticalPathRequest(reference, maxRange, maxCandidates, flags, layer, mask, cancelToken)
        {
            AvoidedTiles = GetAvoidedTiles(entity),
        }, entity);
        RentTacticalSearchState(request);
        _pathRequests.Add(request);

        await request.Task;

        // Only filled in once the flood finds a path, so on any other result it is already the empty list that
        //      result needs - no new one.
        walks?.AddRange(request.CandidateWalks);
        return request.Candidates;
    }

    /// <summary>
    /// Hands <paramref name="request"/> pooled search state: its cost and distance maps and its frontier. They are
    /// only needed until the flood finishes, so they go back in <see cref="ReturnTacticalSearchState"/>.
    /// </summary>
    internal void RentTacticalSearchState(TacticalPathRequest request)
    {
        request.CostSoFar = _polyCostPool.Get();
        request.DistanceSoFar = _polyCostPool.Get();
        request.TacticalFrontier = _polyFrontierPool.Get();
    }

    /// <summary>
    /// Gives a finished request's search state back to the pools. Called once nothing reads it any more - after the
    /// breadcrumb debug has sent its costs - and leaves the request's references to it empty, so that anything
    /// touching it afterwards fails loudly rather than reading another request's search.
    /// </summary>
    private void ReturnTacticalSearchState(TacticalPathRequest request)
    {
        _polyCostPool.Return(request.CostSoFar);
        _polyCostPool.Return(request.DistanceSoFar);
        _polyFrontierPool.Return(request.TacticalFrontier);

        request.CostSoFar = default!;
        request.DistanceSoFar = default!;
        request.TacticalFrontier = default!;
    }

    private PathResult UpdateTacticalPath(TacticalPathRequest request)
    {
        if (request.Task.IsCanceled)
        {
            return PathResult.NoPath;
        }

        if (!TryStartTacticalSlice(request))
        {
            return PathResult.NoPath;
        }

        DebugTools.Assert(!request.Task.IsCompleted);
        request.Stopwatch.Restart();
        var sliceCount = 0;

        // Gated by NodeLimit alone, not MaxCandidates - capping expansion by the requested candidate count
        // would let a single large room exhaust the budget on its own floor tiles before the frontier ever
        // dequeues (and expands past) a farther doorway, making anything beyond it unreachable even though
        // it's well within ExpansionRange. MaxCandidates instead truncates the materialized list below.
        // NodeLimit is over the whole flood, not each slice of it, for the same reason the seed is only planted once.
        while (request.TacticalFrontier.Count > 0 && request.ExpandedCount < NodeLimit)
        {
            if (sliceCount % 20 == 0 && sliceCount > 0 && request.Stopwatch.Elapsed > PathTime)
            {
                return PathResult.Continuing;
            }

            sliceCount++;
            request.ExpandedCount++;

            ExpandTacticalNode(request, request.TacticalFrontier.Take());
        }

        if (request.CostSoFar.Count == 0)
        {
            return PathResult.NoPath;
        }

        PickTacticalCandidates(request);
        return PathResult.Path;
    }

    /// <summary>
    /// Gets <paramref name="request"/> ready for a slice of its flood: seeds it on the first, and checks that there is
    /// something valid to carry on from on every other. False if there is no path.
    /// </summary>
    private bool TryStartTacticalSlice(TacticalPathRequest request)
    {
        // Seeded once, on the first slice only. A flood too slow for one tick carries on where it left off on the
        //      next; seeding it again would re-expand from the start, and the same flood would find different
        //      candidates depending on how many ticks it happened to span.
        if (!request.Started)
        {
            request.Started = true;

            var startNode = GetPoly(request.Start);

            if (startNode == null)
            {
                return false;
            }

            request.TacticalFrontier.Add(0.0f, startNode);
            request.CostSoFar[startNode] = 0.0f;
            request.DistanceSoFar[startNode] = 0.0f;
            return true;
        }

        return request.TacticalFrontier.Count > 0 && request.TacticalFrontier.Peek().IsValid();
    }

    /// <summary>
    /// Reaches every neighbour of <paramref name="currentNode"/> that is in range and cheaper to get to from it.
    /// </summary>
    private void ExpandTacticalNode(TacticalPathRequest request, PathPoly currentNode)
    {
        var currentCost = request.CostSoFar[currentNode];
        var currentDistance = request.DistanceSoFar[currentNode];

        foreach (var neighbor in currentNode.Neighbors)
        {
            var tileCost = GetTileCost(request, currentNode, neighbor);

            if (tileCost.Equals(0f))
            {
                continue;
            }

            // Raw spatial distance, independent of tileCost's door/smash/climb weighting - a door adds a
            // large additive modifier to tileCost (see GetTileCost) so that costlier routes are deprioritized
            // by the priority queue, but that same weighting must not be mistaken for physical distance, or
            // any candidate past a door (even one the NPC can freely open) would get cut off as if it were
            // far away.
            var distance = currentDistance + OctileDistance(currentNode, neighbor);

            if (distance > request.ExpansionRange)
            {
                continue;
            }

            var gScore = currentCost + tileCost;

            // One lookup, not a read and then a write.
            ref var neighborCost = ref CollectionsMarshal.GetValueRefOrAddDefault(request.CostSoFar, neighbor, out var reached);
            if (reached && gScore >= neighborCost)
            {
                continue;
            }

            neighborCost = gScore;
            request.DistanceSoFar[neighbor] = distance;
            request.TacticalFrontier.Add(gScore, neighbor);
        }
    }

    /// <summary>
    /// Fills in <paramref name="request"/>'s candidates, and how far the walk to each is, from its finished flood.
    /// </summary>
    private void PickTacticalCandidates(TacticalPathRequest request)
    {
        request.Candidates.Clear();
        request.CandidateWalks.Clear();

        var tilePolys = _tacticalTilePolyPool.Get();
        var nearDangerPolys = _tacticalTilePolyPool.Get();
        var seenTiles = _tacticalSeenTilePool.Get();

        CollectTacticalTiles(request, tilePolys, nearDangerPolys, seenTiles);

        // Right beside one only if there is nothing else: fires spread, and it may have to lie down to put itself out.
        if (tilePolys.Count == 0)
            (tilePolys, nearDangerPolys) = (nearDangerPolys, tilePolys);

        // Half the cap goes to the nearest tiles, every one of them, and the other half is spread evenly over the
        //      rest of the flood. Taking only the nearest would never offer anything past a few tiles, so no retreat
        //      could get further than that however much its scoring preferred distance; spreading all of it would
        //      skip most of the nearby tiles, which is where cover and flanking positions usually are.
        var nearestCount = Math.Min(tilePolys.Count, (request.MaxCandidates + 1) / 2);

        for (var i = 0; i < nearestCount; i++)
        {
            request.Candidates.Add(tilePolys[i]);
            request.CandidateWalks.Add(request.DistanceSoFar[tilePolys[i]]);
        }

        var remainingCount = tilePolys.Count - nearestCount;
        var spreadCount = request.MaxCandidates - nearestCount;

        if (remainingCount > 0 && spreadCount > 0)
        {
            var stride = MathF.Max(1f, remainingCount / (float)spreadCount);

            for (var i = 0f; i < remainingCount && request.Candidates.Count < request.MaxCandidates; i += stride)
            {
                request.Candidates.Add(tilePolys[nearestCount + (int)i]);
                request.CandidateWalks.Add(request.DistanceSoFar[tilePolys[nearestCount + (int)i]]);
            }
        }

        _tacticalTilePolyPool.Return(tilePolys);
        _tacticalTilePolyPool.Return(nearDangerPolys);
        _tacticalSeenTilePool.Return(seenTiles);
    }

    /// <summary>
    /// Sorts the polys the flood reached that can be stood on into those beside a danger and the rest, nearest first.
    /// </summary>
    private void CollectTacticalTiles(TacticalPathRequest request,
        List<PathPoly> tilePolys,
        List<PathPoly> nearDangerPolys,
        HashSet<(EntityUid, Vector2i, byte)> seenTiles)
    {
        var avoids = request.AvoidedDangers != NpcTileDangerKind.None;

        // One candidate per tile: a tile's polys are near-duplicates as positions, and would crowd the list.
        //      CostSoFar only ever has entries added or updated, never removed, so it enumerates in the order the
        //      flood reached each poly - nearest first.
        foreach (var (poly, _) in request.CostSoFar)
        {
            // Nowhere to stand, for one that avoids it, however much it may have to cross one getting somewhere.
            if (!poly.IsValid() ||
                (avoids && IsDangerous(poly, request.AvoidedDangers)) ||
                !seenTiles.Add((poly.GraphUid, poly.ChunkOrigin, poly.TileIndex)))
                continue;

            if (avoids && IsNearDanger(poly, request.AvoidedDangers))
                nearDangerPolys.Add(poly);
            else
                tilePolys.Add(poly);
        }
    }
}
