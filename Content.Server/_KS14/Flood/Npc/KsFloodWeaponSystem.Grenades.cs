using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Trigger.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Npc;

public sealed partial class KsFloodWeaponSystem
{
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    public const string GrenadeRetreatKey = "FloodGrenadeRetreat";

    private static readonly Vector2i[] RetreatDirections =
    [
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
        new(1, 1), new(-1, -1), new(1, -1), new(-1, 1),
    ];

    /// <summary>
    /// Records a grenade as thrown by this form, which keeps away from it for as long as it is primed.
    /// </summary>
    public void NoteThrownGrenade(Entity<KsFloodWeaponUserComponent?> entity, EntityUid grenadeUid)
    {
        if (_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp))
            entity.Comp.LastThrownGrenade = grenadeUid;
    }

    /// <summary>
    /// Whether a grenade this form threw is still waiting to go off.
    /// </summary>
    public bool IsEvadingGrenade(Entity<KsFloodWeaponUserComponent?> entity)
        => _weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) &&
           entity.Comp.LastThrownGrenade is { } grenadeUid &&
           !TerminatingOrDeleted(grenadeUid) && !EntityManager.IsQueuedForDeletion(grenadeUid) &&
           HasComp<ActiveTimerTriggerComponent>(grenadeUid);

    // Uses the landing point while the grenade is flying, then its current position. The retreat is kept apart
    // from the overseer's rally order.
    private void UpdateGrenadeRetreat(Entity<KsFloodWeaponUserComponent> entity, EntityUid grenadeUid, NPCBlackboard board)
    {
        var origin = Transform(entity).Coordinates;
        var hazard = _grenadeSystem.TryGetLanding(grenadeUid, out var landing) ? landing : Transform(grenadeUid).Coordinates;
        var danger = _pathfindingSystem.GetDangersAt(origin, sweep: true).Posed;
        if (!_transformSystem.InRange(origin, hazard, entity.Comp.GrenadeClearance) && (danger & entity.Comp.GrenadeDanger) == 0)
        {
            board.Remove<EntityCoordinates>(GrenadeRetreatKey);
            return;
        }

        if (board.TryGetValue<EntityCoordinates>(GrenadeRetreatKey, out var current, EntityManager) &&
            _interactionSystem.InRangeUnobstructed(entity.Owner, current, entity.Comp.RetreatSightRange) &&
            !_transformSystem.InRange(current, hazard, entity.Comp.GrenadeClearance) &&
            (_pathfindingSystem.GetDangersAt(current).Posed & entity.Comp.GrenadeDanger) == 0)
            return;

        board.Remove<EntityCoordinates>(GrenadeRetreatKey);
        if (FindRetreat(entity, hazard) is { } retreat)
            _npcSystem.SetBlackboard(entity, GrenadeRetreatKey, retreat);
    }

    // Prefers a nearby safe destination. If the room is too small, gets as far as possible rather than
    // walking towards the blast.
    private EntityCoordinates? FindRetreat(Entity<KsFloodWeaponUserComponent> entity, EntityCoordinates hazard)
    {
        var origin = Transform(entity);
        if (origin.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var gridComponent))
            return null;

        var here = _mapSystem.TileIndicesFor(gridUid, gridComponent, origin.Coordinates);
        var hazardPosition = _transformSystem.ToMapCoordinates(hazard);
        EntityCoordinates? fallback = null;
        var bestSeparation = 0f;
        for (var distance = 1; distance <= entity.Comp.RetreatSearchTiles; distance++)
        {
            foreach (var direction in RetreatDirections)
            {
                if (!TryGetRetreatSpot(entity, (gridUid, gridComponent), here + direction * distance, out var retreat))
                    continue;

                var position = _transformSystem.ToMapCoordinates(retreat);
                if (position.MapId != hazardPosition.MapId)
                    continue;

                var separation = (position.Position - hazardPosition.Position).Length();
                if (separation > entity.Comp.GrenadeClearance &&
                    (_pathfindingSystem.GetDangersAt(retreat).Posed & entity.Comp.GrenadeDanger) == 0)
                    return retreat;

                if (separation > bestSeparation)
                {
                    fallback = retreat;
                    bestSeparation = separation;
                }
            }
        }

        var herePosition = _transformSystem.ToMapCoordinates(origin.Coordinates);
        return bestSeparation > (herePosition.Position - hazardPosition.Position).Length() ? fallback : null;
    }

    private bool TryGetRetreatSpot(Entity<KsFloodWeaponUserComponent> entity, Entity<MapGridComponent> grid, Vector2i tile, out EntityCoordinates spot)
    {
        spot = default;
        if (!_mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var floor) || floor.Tile.IsEmpty ||
            _turfSystem.IsSpace(floor) || _turfSystem.IsTileBlocked(floor, CollisionGroup.MobMask))
            return false;

        spot = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
        return _interactionSystem.InRangeUnobstructed(entity.Owner, spot, entity.Comp.RetreatSightRange);
    }
}
