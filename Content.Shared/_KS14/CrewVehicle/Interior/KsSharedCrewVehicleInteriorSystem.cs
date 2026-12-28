using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._KS14.CrewVehicle.Floor;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.CrewVehicle.Interior;

/// <summary>
///     Finds the vehicle a crew vehicle interior belongs to. Loading interiors is the server's
///         <c>KsCrewVehicleInteriorSystem</c>.
/// </summary>
public abstract partial class KsSharedCrewVehicleInteriorSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsCrewVehicleInteriorComponent> _interiorQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleInteriorMapComponent> _interiorMapQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private AnchorableSystem _anchorableSystem = default!;
    [Dependency] private KsCrewVehicleFloorTileSystem _floorTileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     The interior link of <paramref name="mapUid"/>, if it is a crew vehicle's interior map.
    /// </summary>
    public bool TryGetInteriorMap(EntityUid? mapUid, [NotNullWhen(true)] out Entity<KsCrewVehicleInteriorMapComponent>? interiorMap)
    {
        interiorMap = null;
        if (!_interiorMapQuery.TryComp(mapUid, out var interiorMapComponent))
            return false;

        interiorMap = (mapUid.Value, interiorMapComponent);
        return true;
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is anywhere on a crew vehicle's interior map.
    /// </summary>
    public bool IsInInterior(EntityUid uid)
    {
        return _interiorMapQuery.HasComp(Transform(uid).MapUid);
    }

    /// <summary>
    ///     The vehicle whose interior map <paramref name="insideUid"/> is on.
    /// </summary>
    public bool TryGetVehicle(EntityUid insideUid, [NotNullWhen(true)] out Entity<KsCrewVehicleInteriorComponent>? vehicle)
    {
        vehicle = null;
        if (!TryGetInteriorMap(Transform(insideUid).MapUid, out var interiorMap) ||
            !_interiorQuery.TryComp(interiorMap.Value.Comp.Vehicle, out var interiorComponent))
            return false;

        vehicle = (interiorMap.Value.Comp.Vehicle, interiorComponent);
        return true;
    }

    /// <summary>
    ///     The doorway nearest <paramref name="position"/> among those it is within reach of.
    /// </summary>
    public bool TryFindDoorway(Entity<KsCrewVehicleInteriorComponent> vehicle,
        MapCoordinates position,
        [NotNullWhen(true)] out string? doorway)
    {
        doorway = null;
        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(vehicle.Owner);
        if (position.MapId != Transform(vehicle.Owner).MapID)
            return false;

        var local = KsCrewVehicleHullFrame.WorldToHull(hullPosition, hullRotation, position.Position);
        var nearest = float.MaxValue;
        foreach (var (id, candidate) in vehicle.Comp.Doorways)
        {
            var distance = (local - candidate.Offset).Length();
            if (distance > candidate.Radius || distance >= nearest)
                continue;

            nearest = distance;
            doorway = id;
        }

        return doorway != null;
    }

    /// <summary>
    ///     The vehicle's doorway called <paramref name="doorwayId"/>.
    /// </summary>
    public bool TryGetDoorway(Entity<KsCrewVehicleInteriorComponent> vehicle,
        string doorwayId,
        [NotNullWhen(true)] out KsCrewVehicleDoorway? doorway)
    {
        return vehicle.Comp.Doorways.TryGetValue(doorwayId, out doorway);
    }

    /// <summary>
    ///     Where <paramref name="doorway"/> is in the world, as the hull stands now: where someone leaving by it lands.
    /// </summary>
    public MapCoordinates GetDoorwayPosition(Entity<KsCrewVehicleInteriorComponent> vehicle, KsCrewVehicleDoorway doorway)
    {
        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(vehicle.Owner);
        return new MapCoordinates(KsCrewVehicleHullFrame.HullToWorld(hullPosition, hullRotation, doorway.Offset),
            Transform(vehicle.Owner).MapID);
    }

    /// <summary>
    ///     Whether a mob cannot stand at <paramref name="position"/>: an anchored structure in its way, such as a wall.
    ///         Unanchored things, the hull and whatever is mounted on it among them, do not count.
    /// </summary>
    public bool IsBlockedForMobs(MapCoordinates position)
    {
        if (!_mapSystem.TryFindGridAt(position, out var gridUid, out var gridComponent))
            return false;

        var indices = _mapSystem.TileIndicesFor(gridUid, gridComponent, position);
        return !_anchorableSystem.TileFree((gridUid, gridComponent), indices, (int)CollisionGroup.MobLayer, (int)CollisionGroup.MobMask);
    }

    /// <summary>
    ///     Whether the vehicle stands on floor, in which case whoever leaves it must be put down on floor too.
    /// </summary>
    /// <remarks>
    ///     A vehicle out in space (one that may drive off the floor) lets people out where it is, floor or not: being
    ///         let out into space is better than being kept in.
    /// </remarks>
    public bool StandsOnFloor(EntityUid vehicleUid)
    {
        var transformComponent = Transform(vehicleUid);
        return transformComponent.MapUid is { } mapUid &&
               _floorTileSystem.IsFloor(mapUid, transformComponent.GridUid, _transformSystem.GetWorldPosition(transformComponent));
    }

    /// <summary>
    ///     Whether there is a floor tile at <paramref name="position"/>.
    /// </summary>
    public bool IsFloor(MapCoordinates position)
    {
        return _floorTileSystem.IsFloor(position);
    }

    /// <summary>
    ///     Whether someone standing on <paramref name="interiorMap"/>, not in a view seat, sees the world outside drawn
    ///         behind it (<see cref="KsCrewVehicleInteriorComponent.OutsideBackdrop"/>).
    /// </summary>
    public bool DrawsOutsideBackdrop(Entity<KsCrewVehicleInteriorMapComponent> interiorMap)
    {
        return interiorMap.Comp.OutsideBackdrop;
    }

    /// <summary>
    ///     Where the interior's anchor is on its map, not on its grid, and how far the interior is turned there: its
    ///         grid's turn on the map plus the cabin's on the grid (<see cref="KsCrewVehicleInteriorTransform.GetInteriorRotation"/>).
    ///         What every mapping between a point on the interior map and the world outside takes.
    /// </summary>
    /// <remarks>
    ///     An interior is loaded unrotated, usually at its map's origin, but nothing makes it so. With no grid at all,
    ///         its coordinates are taken as the map's.
    /// </remarks>
    public void GetInteriorFrame(Entity<KsCrewVehicleInteriorMapComponent> interiorMap, out Vector2 anchor, out Angle interiorRotation)
    {
        anchor = interiorMap.Comp.Anchor;
        interiorRotation = interiorMap.Comp.CabinRotation;
        if (!TryGetInteriorGrid(interiorMap.Owner, out var grid))
            return;

        var (gridPosition, gridRotation) = _transformSystem.GetWorldPositionRotation(grid.Value.Owner);
        anchor = gridPosition + gridRotation.RotateVec(interiorMap.Comp.Anchor);
        interiorRotation = KsCrewVehicleInteriorTransform.GetInteriorRotation(gridRotation, interiorMap.Comp.CabinRotation);
    }

    /// <summary>
    ///     The grid on <paramref name="interiorMapUid"/>, an interior's map, that is the interior itself.
    /// </summary>
    public bool TryGetInteriorGrid(EntityUid interiorMapUid, [NotNullWhen(true)] out Entity<MapGridComponent>? grid)
    {
        grid = null;
        var mapChildren = Transform(interiorMapUid).ChildEnumerator;
        while (mapChildren.MoveNext(out var childUid))
        {
            if (!_gridQuery.TryComp(childUid, out var gridComponent))
                continue;

            grid = (childUid, gridComponent);
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Where a point of the vehicle's interior map sits over the world outside, wherever on its map the interior's
    ///         grid lies and however it is turned (<see cref="GetInteriorFrame"/>), as the client lays the interior over
    ///         the backdrop.
    /// </summary>
    public MapCoordinates InteriorToWorld(Entity<KsCrewVehicleInteriorComponent> vehicle, Vector2 interiorMapPoint)
    {
        GetCurrentInteriorFrame(vehicle, out var anchor, out var interiorRotation);
        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(vehicle.Owner);
        var world = KsCrewVehicleInteriorTransform.InteriorToWorld(interiorMapPoint,
            anchor,
            hullPosition,
            hullRotation,
            interiorRotation: interiorRotation);
        return new MapCoordinates(world, Transform(vehicle.Owner).MapID);
    }

    /// <summary>
    ///     The point of the vehicle's interior map that sits over <paramref name="worldPoint"/> outside: the inverse of
    ///         <see cref="InteriorToWorld"/>.
    /// </summary>
    public Vector2 WorldToInterior(Entity<KsCrewVehicleInteriorComponent> vehicle, Vector2 worldPoint)
    {
        GetCurrentInteriorFrame(vehicle, out var anchor, out var interiorRotation);
        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(vehicle.Owner);
        return KsCrewVehicleInteriorTransform.WorldToInterior(worldPoint,
            anchor,
            hullPosition,
            hullRotation,
            interiorRotation: interiorRotation);
    }

    /// <summary>
    ///     <see cref="GetInteriorFrame"/> of the vehicle's interior if it has been loaded, or else the frame the vehicle
    ///         says it will have.
    /// </summary>
    private void GetCurrentInteriorFrame(Entity<KsCrewVehicleInteriorComponent> vehicle, out Vector2 anchor, out Angle interiorRotation)
    {
        if (TryGetInteriorMap(vehicle.Comp.InteriorMap, out var interiorMap))
        {
            GetInteriorFrame(interiorMap.Value, out anchor, out interiorRotation);
            return;
        }

        anchor = vehicle.Comp.InteriorAnchor;
        interiorRotation = KsCrewVehicleHullFrame.GetCabinRotation(vehicle.Comp.CabinFront);
    }

    /// <summary>
    ///     Sets the networked count of living occupants, which only the server keeps.
    /// </summary>
    protected void SetLivingOccupants(Entity<KsCrewVehicleInteriorComponent> vehicle, int count)
    {
        if (vehicle.Comp.LivingOccupants == count)
            return;

        vehicle.Comp.LivingOccupants = count;
        Dirty(vehicle);
    }

    /// <summary>
    ///     Links a freshly loaded map to the vehicle it is the inside of, on both ends.
    /// </summary>
    protected void LinkInterior(Entity<KsCrewVehicleInteriorComponent> vehicle, EntityUid mapUid)
    {
        var interiorMapComponent = EnsureComp<KsCrewVehicleInteriorMapComponent>(mapUid);
        interiorMapComponent.Vehicle = vehicle.Owner;
        interiorMapComponent.Anchor = vehicle.Comp.InteriorAnchor;
        interiorMapComponent.CabinRotation = KsCrewVehicleHullFrame.GetCabinRotation(vehicle.Comp.CabinFront);
        interiorMapComponent.OutsideLightBleed = vehicle.Comp.OutsideLightBleed;
        interiorMapComponent.OutsideBackdrop = vehicle.Comp.OutsideBackdrop;
        interiorMapComponent.CabinAmbient = vehicle.Comp.CabinAmbient;
        Dirty(mapUid, interiorMapComponent);

        vehicle.Comp.InteriorMap = mapUid;
    }
}
