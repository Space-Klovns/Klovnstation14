using System.Numerics;
using Content.Shared.Climbing.Components;
using Content.Shared.Item;
using Content.Shared.Throwing;
using Robust.Shared.Collections;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics.Contacts;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Elevation;

/// <summary>
///     Works out which surfaces (<see cref="KsElevationSurfaceComponent"/>) on its tile an item or a climber is on top of
///         and which it is under (<see cref="KsElevationComponent"/>), as it moves and as surfaces are built and removed.
///         The client draws it accordingly; here, what is on top of a surface stops colliding with it, so something stuck
///         in a wall can be pulled out, and a <see cref="KsStepHeightComponent"/> walks over low surfaces.
/// </summary>
/// <remarks>
///     <para>
///         How it got onto the tile decides. Physics moving it there slid it along the floor: under a surface, unless
///             it is thrown, climbing it, or already as high and stepping across (table to table). Anything else put it
///             there (spawned, dropped, placed with a click, teleported, a map loaded): on top. A surface built where it
///             already is goes over it. <see cref="KsElevationSurfaceComponent.Solid"/> surfaces are never under
///             anything and are never slid onto, so nothing walks along walls.
///     </para>
///     <para>
///         Only items and climbers are tracked. A climber is never under anything: one that passes under a table
///             without climbing it is a mouse, drawn under it already, or flies over it.
///     </para>
/// </remarks>
public abstract partial class KsSharedElevationSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<ClimbableComponent> _climbableQuery = default!;
    [Dependency] private EntityQuery<ClimbingComponent> _climbingQuery = default!;
    [Dependency] private EntityQuery<KsElevationComponent> _elevationQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<KsStepHeightComponent> _stepHeightQuery = default!;
    [Dependency] private EntityQuery<KsElevationSurfaceComponent> _surfaceQuery = default!;
    [Dependency] private EntityQuery<ThrownItemComponent> _thrownItemQuery = default!;

    /// <summary>
    ///     Whether physics is stepping now: a move made meanwhile is physics sliding the entity along, and any other move
    ///         put it where it is.
    /// </summary>
    private bool _inPhysicsStep;

    /// <summary>
    ///     Put on top of something while physics stepped: their contacts with it are dropped once the step is done, not
    ///         in the middle of it.
    /// </summary>
    private readonly HashSet<EntityUid> _dropContactsQueue = new();

    private readonly HashSet<EntityUid> _tileEntities = new();

    /// <summary>
    ///     How something came to be on a surface's tile.
    /// </summary>
    private enum Arrival : byte
    {
        /// <summary>
        ///     Spawned, dropped, placed, teleported: on top of everything there.
        /// </summary>
        PutThere,

        /// <summary>
        ///     Moved there by physics: on top only of what it can get onto from where it was.
        /// </summary>
        Slid,

        /// <summary>
        ///     It was there first, and the surface was built over it.
        /// </summary>
        BuiltOver,
    }

    private enum Placement : byte
    {
        None,
        Above,
        Below,
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> is on top of <paramref name="surfaceUid"/>.
    /// </summary>
    public bool IsAbove(Entity<KsElevationComponent?> entity, EntityUid surfaceUid)
    {
        return _elevationQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) &&
               entity.Comp.Above.Contains(surfaceUid);
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> is under <paramref name="surfaceUid"/>.
    /// </summary>
    public bool IsBelow(Entity<KsElevationComponent?> entity, EntityUid surfaceUid)
    {
        return _elevationQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) &&
               entity.Comp.Below.Contains(surfaceUid);
    }

    /// <summary>
    ///     An item moved in the world, other than only turning.
    /// </summary>
    protected virtual void ItemMoved(EntityUid itemUid)
    {
    }

    [SubscribeLocalEvent]
    private void OnPhysicsBeforeSolve(ref PhysicsUpdateBeforeSolveEvent args)
    {
        _inPhysicsStep = true;
    }

    [SubscribeLocalEvent]
    private void OnPhysicsAfterSolve(ref PhysicsUpdateAfterSolveEvent args)
    {
        _inPhysicsStep = false;
        if (_dropContactsQueue.Count == 0)
            return;

        var queued = new ValueList<EntityUid>();
        foreach (var uid in _dropContactsQueue)
            queued.Add(uid);

        _dropContactsQueue.Clear();
        foreach (var uid in queued)
            DropContactsWithAbove(uid);
    }

    [SubscribeLocalEvent]
    private void OnItemMapInit(Entity<ItemComponent> entity, ref MapInitEvent args)
    {
        Refresh(entity.Owner, Arrival.PutThere);
    }

    [SubscribeLocalEvent]
    private void OnClimbingMapInit(Entity<ClimbingComponent> entity, ref MapInitEvent args)
    {
        // An item that climbs is refreshed as an item.
        if (!_itemQuery.HasComp(entity))
            Refresh(entity.Owner, Arrival.PutThere);
    }

    [SubscribeLocalEvent]
    private void OnItemMove(Entity<ItemComponent> entity, ref MoveEvent args)
    {
        if (args.OnlyRotation)
            return;

        if (!_containerSystem.IsEntityInContainer(entity))
            ItemMoved(entity.Owner);

        OnTrackedMove(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnClimbingMove(Entity<ClimbingComponent> entity, ref MoveEvent args)
    {
        if (!args.OnlyRotation && !_itemQuery.HasComp(entity))
            OnTrackedMove(entity.Owner);
    }

    private void OnTrackedMove(EntityUid uid)
    {
        if (_timing.ApplyingState)
            return;

        Refresh(uid, _inPhysicsStep ? Arrival.Slid : Arrival.PutThere);
    }

    [SubscribeLocalEvent]
    private void OnSurfaceMapInit(Entity<KsElevationSurfaceComponent> entity, ref MapInitEvent args)
    {
        RefreshTile(entity, removed: false);
    }

    /// <summary>
    ///     Also what a deleted surface is forgotten by: it is detached, and so unanchored, while still on its tile, and
    ///         off the grid by the time its components shut down.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSurfaceAnchorStateChanged(Entity<KsElevationSurfaceComponent> entity, ref AnchorStateChangedEvent args)
    {
        RefreshTile(entity, removed: !args.Anchored);
    }

    /// <summary>
    ///     The component removed from a surface still anchored.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSurfaceShutdown(Entity<KsElevationSurfaceComponent> entity, ref ComponentShutdown args)
    {
        if (!Terminating(entity))
            RefreshTile(entity, removed: true);
    }

    /// <summary>
    ///     Something doesn't collide with what it is on top of or still stepping off, nor with a surface no higher than it
    ///         already is, which it walks onto: from steps onto a table, from one table onto the next.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnElevationPreventCollide(Entity<KsElevationComponent> entity, ref PreventCollideEvent args)
    {
        if (args.Cancelled || !args.OurFixture.Hard || !args.OtherFixture.Hard)
            return;

        if (entity.Comp.Above.Contains(args.OtherEntity) || entity.Comp.Leaving.Contains(args.OtherEntity))
        {
            args.Cancelled = true;
            return;
        }

        if (_surfaceQuery.TryComp(args.OtherEntity, out var surfaceComponent) &&
            !surfaceComponent.Solid &&
            surfaceComponent.Height <= GetReachHeight(entity.Comp) + (_stepHeightQuery.CompOrNull(entity)?.Height ?? 0f))
        {
            args.Cancelled = true;
        }
    }

    /// <summary>
    ///     How high something can get onto from where it is: as high as it is, or anywhere on a set of steps, as high as
    ///         their top, which it reaches before it is at their front edge.
    /// </summary>
    private float GetReachHeight(KsElevationComponent elevationComponent)
    {
        var height = elevationComponent.Height;
        foreach (var surfaceUid in elevationComponent.Above)
        {
            if (_surfaceQuery.TryComp(surfaceUid, out var surfaceComponent) && surfaceComponent.Steps)
                height = MathF.Max(height, surfaceComponent.Height);
        }

        return height;
    }

    /// <summary>
    ///     How high <paramref name="surface"/> is at <paramref name="worldPosition"/> on its tile, or null where a
    ///         <see cref="KsElevationSurfaceComponent.Ramp"/> hasn't started yet.
    /// </summary>
    private float? GetHeightAt(Entity<KsElevationSurfaceComponent> surface, Vector2 worldPosition)
    {
        if (!surface.Comp.Ramp)
            return surface.Comp.Height;

        var (center, rotation) = _transformSystem.GetWorldPositionRotation(surface);
        var along = Vector2.Dot(worldPosition - center, rotation.ToWorldVec());
        var start = MathF.Min(surface.Comp.RampStart, 0.49f);
        if (along < start)
            return null;

        return surface.Comp.Height * Math.Clamp((along - start) / (0.5f - start), 0f, 1f);
    }

    [SubscribeLocalEvent]
    private void OnStepHeightPreventCollide(Entity<KsStepHeightComponent> entity, ref PreventCollideEvent args)
    {
        if (!args.Cancelled &&
            args.OurFixture.Hard &&
            args.OtherFixture.Hard &&
            _surfaceQuery.TryComp(args.OtherEntity, out var surfaceComponent) &&
            !surfaceComponent.Solid &&
            surfaceComponent.Height <= entity.Comp.Height)
        {
            args.Cancelled = true;
        }
    }

    /// <summary>
    ///     Refreshes what is on <paramref name="surface"/>'s tile, after it was built there or before it goes.
    /// </summary>
    /// <param name="removed">It is leaving the tile: whatever was on top of it or under it forgets it.</param>
    private void RefreshTile(Entity<KsElevationSurfaceComponent> surface, bool removed)
    {
        // Built, anchored and deleted by the server; the client is sent what came of it.
        if (_netManager.IsClient)
            return;

        var transformComponent = Transform(surface);
        if (transformComponent.GridUid is not { } gridUid ||
            TerminatingOrDeleted(gridUid) ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
        {
            return;
        }

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        _tileEntities.Clear();
        _entityLookupSystem.GetLocalEntitiesIntersecting(
            gridUid,
            tile,
            _tileEntities,
            flags: LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate,
            gridComp: gridComponent);

        foreach (var uid in _tileEntities)
        {
            if (uid != surface.Owner && (_itemQuery.HasComp(uid) || _climbingQuery.HasComp(uid)))
                Refresh(uid, Arrival.BuiltOver, ignoredSurfaceUid: removed ? surface.Owner : null);
        }
    }

    /// <summary>
    ///     Works out what <paramref name="uid"/> is on top of and under now, keeping what it already was for every surface
    ///         still on its tile, unless it was <see cref="Arrival.PutThere"/> again.
    /// </summary>
    /// <param name="ignoredSurfaceUid">A surface still anchored on the tile that is about to go.</param>
    private void Refresh(EntityUid uid, Arrival arrival, EntityUid? ignoredSurfaceUid = null)
    {
        if (TerminatingOrDeleted(uid))
            return;

        var transformComponent = Transform(uid);
        if (!_mapSystem.IsInitialized(transformComponent.MapUid))
            return;

        var elevationComponent = _elevationQuery.CompOrNull(uid);
        var above = new ValueList<EntityUid>();
        var below = new ValueList<EntityUid>();
        var height = 0f;

        if (transformComponent.GridUid is { } gridUid &&
            _gridQuery.TryComp(gridUid, out var gridComponent) &&
            !_containerSystem.IsEntityInContainer(uid))
        {
            var worldPosition = _transformSystem.GetWorldPosition(transformComponent);
            var reachHeight = elevationComponent == null ? 0f : GetReachHeight(elevationComponent);
            var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
            var anchoredEnumerator = _mapSystem.GetAnchoredEntitiesEnumerator(gridUid, gridComponent, tile);
            while (anchoredEnumerator.MoveNext(out var anchoredUid))
            {
                if (anchoredUid == uid ||
                    anchoredUid == ignoredSurfaceUid ||
                    !_surfaceQuery.TryComp(anchoredUid, out var surfaceComponent))
                {
                    continue;
                }

                var surface = new Entity<KsElevationSurfaceComponent>(anchoredUid.Value, surfaceComponent);

                // Behind where a slope starts: floor.
                if (GetHeightAt(surface, worldPosition) is not { } surfaceHeight)
                    continue;

                switch (Place(uid, surface, surfaceHeight, reachHeight, elevationComponent, arrival))
                {
                    case Placement.Above:
                        above.Add(surface);
                        height = MathF.Max(height, surfaceHeight);
                        break;
                    case Placement.Below:
                        below.Add(surface);
                        break;
                }
            }
        }

        Box2? worldBounds = null;
        var behind = new ValueList<EntityUid>();
        if (_physicsQuery.TryComp(uid, out var physicsComponent) &&
            _fixturesQuery.TryComp(uid, out var fixturesComponent) &&
            !_containerSystem.IsEntityInContainer(uid))
        {
            worldBounds = _physicsSystem.GetWorldAABB(uid, fixturesComponent, physicsComponent, transformComponent);
            if (_climbingQuery.HasComp(uid) && !_itemQuery.HasComp(uid))
                AddBehind((uid, fixturesComponent, transformComponent), worldBounds.Value, height, ref above, ref behind);
        }

        if (elevationComponent == null)
        {
            if (above.Count == 0 && below.Count == 0 && behind.Count == 0)
                return;

            elevationComponent = EnsureComp<KsElevationComponent>(uid);
        }

        var leaving = new ValueList<EntityUid>();
        if (worldBounds is { } bounds && (elevationComponent.Above.Count > 0 || elevationComponent.Leaving.Count > 0))
        {
            AddLeaving(elevationComponent.Above, ref above, bounds, ref leaving);
            AddLeaving(elevationComponent.Leaving, ref above, bounds, ref leaving);
        }

        // On a slope the height changes as it walks, with nothing else changing.
        if (SameSurfaces(elevationComponent.Above, ref above) &&
            SameSurfaces(elevationComponent.Below, ref below) &&
            SameSurfaces(elevationComponent.Leaving, ref leaving) &&
            SameSurfaces(elevationComponent.Behind, ref behind) &&
            elevationComponent.Height.Equals(height))
        {
            return;
        }

        var newlyAbove = false;
        foreach (var surfaceUid in above)
            newlyAbove |= !elevationComponent.Above.Contains(surfaceUid);

        elevationComponent.Above.Clear();
        foreach (var surfaceUid in above)
            elevationComponent.Above.Add(surfaceUid);

        elevationComponent.Below.Clear();
        foreach (var surfaceUid in below)
            elevationComponent.Below.Add(surfaceUid);

        elevationComponent.Leaving.Clear();
        foreach (var surfaceUid in leaving)
            elevationComponent.Leaving.Add(surfaceUid);

        elevationComponent.Behind.Clear();
        foreach (var surfaceUid in behind)
            elevationComponent.Behind.Add(surfaceUid);

        elevationComponent.Height = height;
        Dirty(uid, elevationComponent);

        if (newlyAbove)
        {
            if (_inPhysicsStep)
                _dropContactsQueue.Add(uid);
            else
                DropContactsWithAbove(uid);
        }

        var changedEvent = new KsElevationChangedEvent();
        RaiseLocalEvent(uid, ref changedEvent);
    }

    /// <param name="surfaceHeight">How high <paramref name="surface"/> is where <paramref name="uid"/> is.</param>
    /// <param name="reachHeight">How high <paramref name="uid"/> could get onto from where it was (<see cref="GetReachHeight"/>).</param>
    private Placement Place(
        EntityUid uid,
        Entity<KsElevationSurfaceComponent> surface,
        float surfaceHeight,
        float reachHeight,
        KsElevationComponent? elevationComponent,
        Arrival arrival)
    {
        if (surface.Comp.Steps)
            return Placement.Above;

        if (arrival != Arrival.PutThere && elevationComponent != null)
        {
            if (elevationComponent.Above.Contains(surface))
                return Placement.Above;

            if (elevationComponent.Below.Contains(surface))
                return Placement.Below;
        }

        switch (arrival)
        {
            case Arrival.PutThere:
                return Placement.Above;
            case Arrival.BuiltOver:
                return surface.Comp.Solid ? Placement.Above : NotAbove(uid);
            default:
                // Stuck against a wall is not on it, however it hit it.
                if (surface.Comp.Solid)
                    return Placement.None;

                return _thrownItemQuery.HasComp(uid) || CanStepOnto(uid, surface, surfaceHeight, reachHeight)
                    ? Placement.Above
                    : NotAbove(uid);
        }
    }

    private Placement NotAbove(EntityUid uid)
    {
        return _itemQuery.HasComp(uid) ? Placement.Below : Placement.None;
    }

    private bool CanStepOnto(EntityUid uid, Entity<KsElevationSurfaceComponent> surface, float surfaceHeight, float reachHeight)
    {
        if (_climbingQuery.TryComp(uid, out var climbingComponent) &&
            climbingComponent.IsClimbing &&
            _climbableQuery.HasComp(surface))
        {
            return true;
        }

        var stepHeight = _stepHeightQuery.CompOrNull(uid)?.Height ?? 0f;
        return reachHeight + stepHeight >= surfaceHeight;
    }

    /// <summary>
    ///     Adds to <paramref name="behind"/> each surface on the tiles <paramref name="worldBounds"/> covers that the entity
    ///         isn't on top of, is lower than, and would bump into: a table it has walked up against, or is climbing steps
    ///         beside and isn't up to yet. Steps and walls aren't drawn over anything.
    /// </summary>
    private void AddBehind(
        Entity<FixturesComponent, TransformComponent> entity,
        Box2 worldBounds,
        float height,
        ref ValueList<EntityUid> above,
        ref ValueList<EntityUid> behind)
    {
        if (entity.Comp2.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        // What its body bumps into, not what its sensors (the climb sensor, which looks for tables) notice.
        var hardMask = 0;
        foreach (var fixture in entity.Comp1.Fixtures.Values)
        {
            if (fixture.Hard)
                hardMask |= fixture.CollisionMask;
        }

        if (hardMask == 0)
            return;

        var localBounds = _transformSystem.GetInvWorldMatrix(gridUid).TransformBox(worldBounds);
        var anchoredEnumerator = _mapSystem.GetLocalAnchoredEntities(gridUid, gridComponent, localBounds);
        while (anchoredEnumerator.MoveNext())
        {
            var surfaceUid = anchoredEnumerator.Current;
            if (above.Contains(surfaceUid) ||
                behind.Contains(surfaceUid) ||
                !_surfaceQuery.TryComp(surfaceUid, out var surfaceComponent) ||
                surfaceComponent.Solid ||
                surfaceComponent.Steps ||
                surfaceComponent.Height <= height ||
                !_physicsQuery.TryComp(surfaceUid, out var surfacePhysicsComponent) ||
                (hardMask & surfacePhysicsComponent.CollisionLayer) == 0)
            {
                continue;
            }

            behind.Add(surfaceUid);
        }
    }

    /// <summary>
    ///     Adds to <paramref name="leaving"/> each of <paramref name="surfaces"/> that it is no longer on top of but still
    ///         overlaps.
    /// </summary>
    private void AddLeaving(
        List<EntityUid> surfaces,
        ref ValueList<EntityUid> above,
        Box2 worldBounds,
        ref ValueList<EntityUid> leaving)
    {
        foreach (var surfaceUid in surfaces)
        {
            // Without a body there is nothing to collide with to step off: steps.
            if (above.Contains(surfaceUid) ||
                leaving.Contains(surfaceUid) ||
                TerminatingOrDeleted(surfaceUid) ||
                !_surfaceQuery.HasComp(surfaceUid) ||
                !_physicsQuery.TryComp(surfaceUid, out var physicsComponent) ||
                !_fixturesQuery.TryComp(surfaceUid, out var fixturesComponent))
            {
                continue;
            }

            if (_physicsSystem.GetWorldAABB(surfaceUid, fixturesComponent, physicsComponent).Intersects(worldBounds))
                leaving.Add(surfaceUid);
        }
    }

    private static bool SameSurfaces(List<EntityUid> current, ref ValueList<EntityUid> surfaces)
    {
        if (current.Count != surfaces.Count)
            return false;

        foreach (var surfaceUid in surfaces)
        {
            if (!current.Contains(surfaceUid))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Ends the hard contacts <paramref name="uid"/> has with what it is on top of now: the next ones are prevented
    ///         (<see cref="OnElevationPreventCollide"/>), but one there already, as with an item lying in a wall, would
    ///         keep pushing it out.
    /// </summary>
    private void DropContactsWithAbove(EntityUid uid)
    {
        if (!_elevationQuery.TryComp(uid, out var elevationComponent) ||
            elevationComponent.Above.Count == 0 ||
            !_fixturesQuery.TryComp(uid, out var fixturesComponent))
        {
            return;
        }

        var contacts = new ValueList<Contact>();
        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            foreach (var contact in fixture.Contacts.Values)
            {
                if (contact.Hard && elevationComponent.Above.Contains(contact.OtherEnt(uid)) && !contacts.Contains(contact))
                    contacts.Add(contact);
            }
        }

        foreach (var contact in contacts)
            _physicsSystem.DestroyContact(contact);
    }
}
