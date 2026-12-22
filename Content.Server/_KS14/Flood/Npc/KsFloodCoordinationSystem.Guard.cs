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

    /// <summary>
    /// Takes a free post around the nearest overseer, or failing that the nearest growth.
    /// </summary>
    private EntityCoordinates? FindGuardPosition(Entity<KsFloodAssignmentComponent> entity)
    {
        if (Transform(entity).GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var gridComponent) ||
            FindGuardAnchor(entity, gridUid) is not { } anchorUid ||
            FindGuardTile(entity, (gridUid, gridComponent), anchorUid) is not { } post)
            return null;

        _guardSlots.Add((gridUid, post));
        _guardCounts[anchorUid] = _guardCounts.GetValueOrDefault(anchorUid) + 1;
        return _mapSystem.GridTileToLocal(gridUid, gridComponent, post);
    }

    private EntityUid? FindGuardAnchor(Entity<KsFloodAssignmentComponent> entity, EntityUid gridUid)
    {
        EntityUid? anchorUid = null;
        var bestScore = float.PositiveInfinity;
        foreach (var candidateUid in _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.Radius))
        {
            if (TerminatingOrDeleted(candidateUid) || EntityManager.IsQueuedForDeletion(candidateUid) ||
                Transform(candidateUid).GridUid != gridUid ||
                _guardCounts.GetValueOrDefault(candidateUid) >= entity.Comp.MaxGuardsPerAnchor)
                continue;

            var isLeader = TryComp<KsFloodFormComponent>(candidateUid, out var formComponent) &&
                           formComponent.Form == KsFloodFormKind.Overseer && _mobStateSystem.IsAlive(candidateUid);
            if (!isLeader && !HasComp<KsFloodGrowthComponent>(candidateUid))
                continue;

            var distance = (_transformSystem.GetMapCoordinates(entity.Owner).Position -
                            _transformSystem.GetMapCoordinates(candidateUid).Position).LengthSquared();
            var score = distance + (isLeader ? 0f : entity.Comp.GrowthGuardPenalty);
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
