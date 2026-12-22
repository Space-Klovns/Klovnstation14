using Content.Server.NPC;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Npc;

public sealed partial class KsFloodCoordinationSystem
{
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    private readonly HashSet<(EntityUid Grid, Vector2i Tile)> _guardSlots = new();
    private readonly Dictionary<EntityUid, int> _guardCounts = new();

    // Carriers are expendable assault units, not sentries.
    private bool WantsGuardPost(Entity<KsFloodAssignmentComponent> entity)
        => entity.Comp.Focus == null && Comp<KsFloodFormComponent>(entity).Form != KsFloodFormKind.Carrier;

    // Claims the post already held if it still does its job, and forgets it otherwise.
    private void KeepGuardPost(Entity<KsFloodAssignmentComponent> entity)
    {
        if (WantsGuardPost(entity) && entity.Comp.GuardPosition is { } post && entity.Comp.GuardAnchor is { } anchorUid &&
            Transform(entity).GridUid is { } gridUid && TryComp<MapGridComponent>(gridUid, out var gridComponent) &&
            IsGuardAnchor(entity, gridUid, anchorUid) &&
            _transformSystem.InRange(entity.Owner, anchorUid, entity.Comp.Radius))
        {
            var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, post);
            var offset = tile - _mapSystem.TileIndicesFor(gridUid, gridComponent, Transform(anchorUid).Coordinates);
            if (Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) == entity.Comp.GuardRingTiles &&
                IsUsablePost(entity, (gridUid, gridComponent), anchorUid, tile))
            {
                ReserveGuardPost(gridUid, tile, anchorUid);
                return;
            }
        }

        entity.Comp.GuardPosition = null;
        entity.Comp.GuardAnchor = null;
    }

    private void AssignGuardPost(Entity<KsFloodAssignmentComponent> entity, NPCBlackboard board)
    {
        if (entity.Comp.GuardPosition == null && WantsGuardPost(entity))
            TakeGuardPost(entity);

        SetKey(entity, board, GuardPositionKey, entity.Comp.GuardPosition);
    }

    /// <summary>
    /// Takes a free post around the nearest overseer, or failing that the nearest growth.
    /// </summary>
    private void TakeGuardPost(Entity<KsFloodAssignmentComponent> entity)
    {
        if (Transform(entity).GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var gridComponent) ||
            FindGuardAnchor(entity, gridUid) is not { } anchorUid ||
            FindGuardTile(entity, (gridUid, gridComponent), anchorUid) is not { } post)
            return;

        ReserveGuardPost(gridUid, post, anchorUid);
        entity.Comp.GuardPosition = _mapSystem.GridTileToLocal(gridUid, gridComponent, post);
        entity.Comp.GuardAnchor = anchorUid;
    }

    private void ReserveGuardPost(EntityUid gridUid, Vector2i tile, EntityUid anchorUid)
    {
        _guardSlots.Add((gridUid, tile));
        _guardCounts[anchorUid] = _guardCounts.GetValueOrDefault(anchorUid) + 1;
    }

    private bool IsLeader(EntityUid uid)
        => TryComp<KsFloodFormComponent>(uid, out var formComponent) &&
           formComponent.Form == KsFloodFormKind.Overseer && _mobStateSystem.IsAlive(uid);

    private bool IsGuardAnchor(Entity<KsFloodAssignmentComponent> entity, EntityUid gridUid, EntityUid anchorUid)
        => !TerminatingOrDeleted(anchorUid) && !EntityManager.IsQueuedForDeletion(anchorUid) &&
           Transform(anchorUid).GridUid == gridUid &&
           _guardCounts.GetValueOrDefault(anchorUid) < entity.Comp.MaxGuardsPerAnchor &&
           (IsLeader(anchorUid) || HasComp<KsFloodGrowthComponent>(anchorUid));

    private EntityUid? FindGuardAnchor(Entity<KsFloodAssignmentComponent> entity, EntityUid gridUid)
    {
        EntityUid? anchorUid = null;
        var bestScore = float.PositiveInfinity;
        foreach (var candidateUid in _guardAnchors)
        {
            if (!IsGuardAnchor(entity, gridUid, candidateUid) ||
                !_transformSystem.InRange(entity.Owner, candidateUid, entity.Comp.Radius))
                continue;

            var distance = (_transformSystem.GetMapCoordinates(entity.Owner).Position -
                            _transformSystem.GetMapCoordinates(candidateUid).Position).LengthSquared();
            var score = distance + (IsLeader(candidateUid) ? 0f : entity.Comp.GrowthGuardPenalty);
            if (score < bestScore || score == bestScore && anchorUid is { } previousUid && candidateUid.CompareTo(previousUid) < 0)
            {
                anchorUid = candidateUid;
                bestScore = score;
            }
        }

        return anchorUid;
    }

    // Distinct positions around (not on top of) the anchor, close enough to actually defend it.
    private Vector2i? FindGuardTile(Entity<KsFloodAssignmentComponent> entity, Entity<MapGridComponent> grid, EntityUid anchorUid)
    {
        var center = _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, Transform(anchorUid).Coordinates);
        var here = _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, Transform(entity).Coordinates);
        var ring = entity.Comp.GuardRingTiles;
        Vector2i? best = null;
        var bestDistance = float.PositiveInfinity;
        for (var x = -ring; x <= ring; x++)
        for (var y = -ring; y <= ring; y++)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring)
                continue;

            var tile = center + new Vector2i(x, y);
            if (!IsUsablePost(entity, grid, anchorUid, tile))
                continue;

            var offset = tile - here;
            var distance = (float)offset.X * offset.X + (float)offset.Y * offset.Y;
            if (distance >= bestDistance)
                continue;

            best = tile;
            bestDistance = distance;
        }

        return best;
    }

    private bool IsUsablePost(Entity<KsFloodAssignmentComponent> entity, Entity<MapGridComponent> grid, EntityUid anchorUid, Vector2i tile)
    {
        if (_guardSlots.Contains((grid.Owner, tile)) ||
            !_mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var floor) || floor.Tile.IsEmpty ||
            _turfSystem.IsSpace(floor) || _turfSystem.IsTileBlocked(floor, CollisionGroup.MobMask))
            return false;

        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
        return _interactionSystem.InRangeUnobstructed(entity.Owner, coordinates, entity.Comp.Radius) &&
               _interactionSystem.InRangeUnobstructed(anchorUid, coordinates, entity.Comp.GuardSightRange);
    }
}
