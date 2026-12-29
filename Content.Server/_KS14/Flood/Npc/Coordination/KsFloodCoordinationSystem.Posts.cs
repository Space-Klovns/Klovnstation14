using System.Numerics;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Npc.Coordination;

/// <summary>
/// Works out where the guards of a nest stand: spread over the ways to it, inside the room and in sight of it.
/// </summary>
public sealed partial class KsFloodCoordinationSystem
{
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;

    // The nearest a guard stands, in steps. Room for the nest to be got at by its own.
    private const int MinimumPostSteps = 2;

    // How far two posts must be apart, in tiles.
    private const float PostSpacing = 1.5f;

    // How far a way in must be from every post to be worth one of its own, in tiles.
    private const float PostCover = 2.5f;

    // Where each way first comes to somewhere a guard could stand, and how many ways lead there from further out. Zero
    // for a corner that leads nowhere.
    private readonly Dictionary<Vector2i, int> _waysIn = new();
    private readonly List<Vector2i> _postCandidates = new();
    private readonly HashSet<Vector2i> _candidateTiles = new();

    // One a pass, whoever has waited longest.
    private void LayOutOneNest()
    {
        Entity<KsFloodNestComponent>? due = null;
        foreach (var nest in _nests)
        {
            if (!TryGetNestTile(nest, out var grid, out var tile))
                continue;

            if (_gameTiming.CurTime < nest.Comp.NextLayout)
            {
                if (nest.Comp.LaidOutAt is { } laidOutAt && laidOutAt == (grid.Owner, tile))
                    continue;

                // It moved, so its posts are wrong now.
                nest.Comp.NextLayout = _gameTiming.CurTime;
            }

            if (due is not { } other || nest.Comp.NextLayout < other.Comp.NextLayout)
                due = nest;
        }

        if (due is { } next)
            LayOutNest(next);
    }

    private void LayOutNest(Entity<KsFloodNestComponent> nest)
    {
        nest.Comp.NextLayout = _gameTiming.CurTime + nest.Comp.LayoutInterval;
        if (!TryGetNestTile(nest, out var grid, out var nestTile))
            return;

        _nestSteps.Clear();
        _squadCoverSystem.FloodTiles(nest, grid, nestTile, nest.Comp.ApproachRange, _nestSteps, stopAtDoors: false);

        // Nothing at all around it is a navmesh that is still being built, or a nest that is walled in: look again when
        // nothing else is due.
        if (_nestSteps.Count <= 1)
        {
            nest.Comp.NextLayout = _gameTiming.CurTime;
            return;
        }

        nest.Comp.LaidOutAt = (grid.Owner, nestTile);
        nest.Comp.Posts.Clear();
        FindPostCandidates(nest, grid);
        FindWaysIn(nestTile, nest.Comp.ApproachRange);
        PickPosts(nest.Comp.Posts, Math.Max(nest.Comp.Guards, nest.Comp.AlarmedGuards));
    }

    private void FindPostCandidates(Entity<KsFloodNestComponent> nest, Entity<MapGridComponent> grid)
    {
        _postCandidates.Clear();
        var nestPosition = _transformSystem.GetMapCoordinates(nest.Owner);
        foreach (var (tile, steps) in _nestSteps)
        {
            if (steps < MinimumPostSteps || steps > nest.Comp.PostRange ||
                !_tileSystem.IsOpenTile(grid, tile, CollisionGroup.MobMask) || HasDoor(grid, tile))
                continue;

            var position = _transformSystem.ToMapCoordinates(_mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
            if (_lineOfSightSystem.InLineOfSight(nestPosition, position, nest.Comp.PostRange + 1f))
                _postCandidates.Add(tile);
        }

        // Nobody stands where the rest of the hive has to squeeze past, unless it is like that everywhere.
        if (_postCandidates.Exists(tile => !IsPassage(tile)))
            _postCandidates.RemoveAll(IsPassage);
    }

    // Whether the way through a tile is a single tile wide.
    private bool IsPassage(Vector2i tile)
        => !_nestSteps.ContainsKey(tile + new Vector2i(1, 0)) && !_nestSteps.ContainsKey(tile - new Vector2i(1, 0)) ||
           !_nestSteps.ContainsKey(tile + new Vector2i(0, 1)) && !_nestSteps.ContainsKey(tile - new Vector2i(0, 1));

    // A guard standing in a doorway would keep it open.
    private bool HasDoor(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (_doorQuery.HasComp(uid.Value))
                return true;
        }

        return false;
    }

    // Walks in from the end of every way to the nest, and notes where each first comes to somewhere a guard could stand.
    private void FindWaysIn(Vector2i nestTile, int approachRange)
    {
        _waysIn.Clear();
        _candidateTiles.Clear();
        _candidateTiles.UnionWith(_postCandidates);
        foreach (var (tile, steps) in _nestSteps)
        {
            if (!IsEndOfWay(tile, steps))
                continue;

            var current = tile;
            while (!_candidateTiles.Contains(current) && TryStepInwards(current, tile, nestTile, out var next))
                current = next;

            if (_candidateTiles.Contains(current))
                _waysIn[current] = _waysIn.GetValueOrDefault(current) + (steps >= approachRange ? 1 : 0);
        }
    }

    private bool IsEndOfWay(Vector2i tile, int steps)
    {
        foreach (var offset in KsFloodTileSystem.Neighbours)
        {
            if (_nestSteps.TryGetValue(tile + offset, out var other) && other > steps)
                return false;
        }

        return true;
    }

    // Of the shortest ways, the one closest to the straight line, as someone walking there would take.
    private bool TryStepInwards(Vector2i tile, Vector2i startTile, Vector2i nestTile, out Vector2i next)
    {
        next = tile;
        var steps = _nestSteps[tile];
        var line = (Vector2)(nestTile - startTile);
        var best = float.PositiveInfinity;
        foreach (var offset in KsFloodTileSystem.Neighbours)
        {
            var neighbour = tile + offset;
            if (!_nestSteps.TryGetValue(neighbour, out var other) || other >= steps)
                continue;

            var away = (Vector2)(neighbour - startTile);
            var deviation = MathF.Abs(line.X * away.Y - line.Y * away.X);
            if (deviation >= best)
                continue;

            best = deviation;
            next = neighbour;
        }

        return next != tile;
    }

    // The first post is on the widest way in, and each after it on the one furthest from the posts there are, so that a side
    // that is open altogether does not take every guard. Corners come after the ways in, and any other floor last.
    private void PickPosts(List<Vector2i> posts, int count)
    {
        while (posts.Count < count)
        {
            Vector2i? best = null;
            var bestTier = 0;
            var bestScore = 0f;
            foreach (var candidate in _postCandidates)
            {
                var distance = GetDistanceToPosts(posts, candidate);
                if (distance < PostSpacing)
                    continue;

                var tier = 0;
                if (distance >= PostCover && _waysIn.TryGetValue(candidate, out var ways))
                    tier = ways > 0 ? 2 : 1;

                var score = posts.Count == 0 ? _waysIn.GetValueOrDefault(candidate) : distance;
                if (best != null && (tier < bestTier || tier == bestTier && score <= bestScore))
                    continue;

                best = candidate;
                bestTier = tier;
                bestScore = score;
            }

            if (best is not { } post)
                return;

            posts.Add(post);
        }
    }

    private static float GetDistanceToPosts(List<Vector2i> posts, Vector2i tile)
    {
        var nearest = float.PositiveInfinity;
        foreach (var post in posts)
            nearest = MathF.Min(nearest, (post - tile).Length);

        return nearest;
    }
}
