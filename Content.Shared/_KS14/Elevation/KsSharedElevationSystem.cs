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
///         (<see cref="KsElevationComponent"/>), as it moves and as surfaces are built and removed. What is on top of a
///         surface stops colliding with it, so something stuck in a wall can be pulled out of it, and a mob on steps walks
///         onto the table beside them; the client draws a mob on top raised.
/// </summary>
/// <remarks>
///     <para>
///         How it got onto the tile decides. Physics moving it there slid it along the floor: not on top, unless it is
///             thrown, climbing it, or already as high and stepping across (steps to table, table to table). Anything
///             else put it there (spawned, dropped, placed with a click, teleported, a map initialised): on top. A
///             surface built where it already is doesn't lift it. A <see cref="KsElevationSurfaceComponent.Solid"/>
///             surface is only ever under something whose middle is inside it, so nothing walks along walls or through
///             the solid half of a diagonal one.
///     </para>
///     <para>
///         Only items and climbers are tracked, and items only against surfaces they would collide with.
///     </para>
/// </remarks>
public abstract partial class KsSharedElevationSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private FixtureSystem _fixtureSystem = default!;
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
    [Dependency] private EntityQuery<KsElevationSurfaceComponent> _surfaceQuery = default!;
    [Dependency] private EntityQuery<ThrownItemComponent> _thrownItemQuery = default!;

    /// <summary>
    ///     Put on top of something: their hard contacts with it are dropped at the next physics step, not from inside
    ///         whatever moved them, which may be the engine in the middle of moving a grid.
    /// </summary>
    private readonly HashSet<EntityUid> _dropContactsQueue = new();

    /// <summary>
    ///     Tiles a surface was built on or removed from, refreshed in <see cref="Update"/> rather than from inside the
    ///         anchoring, which tile removal and grid splits raise in the middle of reparenting.
    /// </summary>
    private readonly HashSet<(EntityUid GridUid, Vector2i Tile)> _tileRefreshQueue = new();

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

    /// <summary>
    ///     An item came out into the world from a hand or a container: dropped, placed, thrown.
    /// </summary>
    protected virtual void ItemPutDown(EntityUid itemUid)
    {
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_tileRefreshQueue.Count == 0)
            return;

        // Refreshing raises events whose handlers may build or remove a surface, queueing more.
        var tiles = new ValueList<(EntityUid GridUid, Vector2i Tile)>();
        foreach (var tile in _tileRefreshQueue)
            tiles.Add(tile);

        _tileRefreshQueue.Clear();
        foreach (var (gridUid, tile) in tiles)
            RefreshTile(gridUid, tile);
    }

    [SubscribeLocalEvent]
    private void OnPhysicsBeforeSolve(ref PhysicsUpdateBeforeSolveEvent args)
    {
        DrainDropContactsQueue();
    }

    [SubscribeLocalEvent]
    private void OnPhysicsAfterSolve(ref PhysicsUpdateAfterSolveEvent args)
    {
        DrainDropContactsQueue();
    }

    private void DrainDropContactsQueue()
    {
        if (_dropContactsQueue.Count == 0)
            return;

        // Ending a contact raises EndCollideEvent, whose handlers may move something onto a surface, queueing more.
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

        if (args.ParentChanged && !_containerSystem.IsEntityInContainer(entity))
            ItemPutDown(entity.Owner);

        OnTrackedMove(entity.Owner, ref args);
    }

    [SubscribeLocalEvent]
    private void OnClimbingMove(Entity<ClimbingComponent> entity, ref MoveEvent args)
    {
        if (!args.OnlyRotation && !_itemQuery.HasComp(entity))
            OnTrackedMove(entity.Owner, ref args);
    }

    private void OnTrackedMove(EntityUid uid, ref MoveEvent args)
    {
        if (_timing.ApplyingState)
            return;

        Refresh(uid, GetArrival(ref args));
    }

    /// <summary>
    ///     A move made while physics steps (a body moving, a controller sliding it) slid it there. Anything else, or a
    ///         jump no physics step makes (to another parent, or more than a tile at once, as a portal entered from a
    ///         collision does), put it there.
    /// </summary>
    private Arrival GetArrival(ref MoveEvent args)
    {
        if (_physicsSystem.EffectiveCurTime == null || args.ParentChanged)
            return Arrival.PutThere;

        return (args.NewPosition.Position - args.OldPosition.Position).LengthSquared() > 1f
            ? Arrival.PutThere
            : Arrival.Slid;
    }

    [SubscribeLocalEvent]
    private void OnSurfaceMapInit(Entity<KsElevationSurfaceComponent> entity, ref MapInitEvent args)
    {
        QueueTileRefresh(Transform(entity));
    }

    /// <summary>
    ///     Also what a deleted surface is forgotten by: it is detached, and so unanchored, while still on its tile.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSurfaceAnchorStateChanged(Entity<KsElevationSurfaceComponent> entity, ref AnchorStateChangedEvent args)
    {
        QueueTileRefresh(args.Transform);
    }

    /// <summary>
    ///     The component removed from a surface still anchored.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSurfaceShutdown(Entity<KsElevationSurfaceComponent> entity, ref ComponentShutdown args)
    {
        if (!Terminating(entity))
            QueueTileRefresh(Transform(entity));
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
            surfaceComponent.Height <= GetReachHeight(entity.Comp))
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

    private void QueueTileRefresh(TransformComponent surfaceTransform)
    {
        // Built, anchored and deleted by the server; the client is sent what came of it.
        if (_netManager.IsClient ||
            surfaceTransform.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent) ||
            !_mapSystem.IsInitialized(surfaceTransform.MapUid))
        {
            return;
        }

        _tileRefreshQueue.Add((gridUid, _mapSystem.TileIndicesFor(gridUid, gridComponent, surfaceTransform.Coordinates)));
    }

    /// <summary>
    ///     Refreshes what is on a tile a surface was built on or removed from.
    /// </summary>
    private void RefreshTile(EntityUid gridUid, Vector2i tile)
    {
        if (TerminatingOrDeleted(gridUid) || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        _tileEntities.Clear();
        _entityLookupSystem.GetLocalEntitiesIntersecting(
            gridUid,
            tile,
            _tileEntities,
            flags: LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate,
            gridComp: gridComponent);

        // Copied out: refreshing raises events, whose handlers may come back here.
        var tracked = new ValueList<EntityUid>();
        foreach (var uid in _tileEntities)
        {
            if (_itemQuery.HasComp(uid) || _climbingQuery.HasComp(uid))
                tracked.Add(uid);
        }

        foreach (var uid in tracked)
            Refresh(uid, Arrival.BuiltOver);
    }

    /// <summary>
    ///     Works out what <paramref name="uid"/> is on top of now, keeping what it already was for every surface still on
    ///         its tile, unless it was <see cref="Arrival.PutThere"/> again.
    /// </summary>
    private void Refresh(EntityUid uid, Arrival arrival)
    {
        if (TerminatingOrDeleted(uid))
            return;

        var transformComponent = Transform(uid);
        if (!_mapSystem.IsInitialized(transformComponent.MapUid))
            return;

        var elevationComponent = _elevationQuery.CompOrNull(uid);
        var wasAnywhere = elevationComponent != null &&
                          (elevationComponent.Above.Count > 0 || elevationComponent.Leaving.Count > 0);
        var inContainer = _containerSystem.IsEntityInContainer(uid);

        var above = new ValueList<EntityUid>();
        var height = 0f;
        Vector2? worldPosition = null;

        if (!inContainer &&
            transformComponent.GridUid is { } gridUid &&
            _gridQuery.TryComp(gridUid, out var gridComponent))
        {
            // A climber is drawn raised on anything; an item cares only about what it would collide with.
            var everySurface = _climbingQuery.HasComp(uid);
            var physicsComponent = _physicsQuery.CompOrNull(uid);
            var reachHeight = elevationComponent == null ? 0f : GetReachHeight(elevationComponent);
            var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
            var anchoredEnumerator = _mapSystem.GetAnchoredEntitiesEnumerator(gridUid, gridComponent, tile);
            while (anchoredEnumerator.MoveNext(out var anchoredUid))
            {
                if (anchoredUid == uid || !_surfaceQuery.TryComp(anchoredUid, out var surfaceComponent))
                    continue;

                var surface = new Entity<KsElevationSurfaceComponent>(anchoredUid.Value, surfaceComponent);
                if (!everySurface && !CanCollide(physicsComponent, surface))
                    continue;

                var surfaceHeight = surfaceComponent.Height;
                if (surfaceComponent.Ramp)
                {
                    worldPosition ??= _transformSystem.GetWorldPosition(transformComponent);

                    // Behind where a slope starts: floor.
                    if (GetHeightAt(surface, worldPosition.Value) is not { } rampHeight)
                        continue;

                    surfaceHeight = rampHeight;
                }

                if (!IsOnTop(uid, surface, surfaceHeight, reachHeight, elevationComponent, arrival, transformComponent, ref worldPosition))
                    continue;

                above.Add(surface);
                height = MathF.Max(height, surfaceHeight);
            }
        }

        // Not on anything, and wasn't: nothing to do, which is every move of nearly everything.
        if (above.Count == 0 && !wasAnywhere)
            return;

        elevationComponent ??= EnsureComp<KsElevationComponent>(uid);

        var leaving = new ValueList<EntityUid>();
        if (wasAnywhere &&
            !inContainer &&
            _physicsQuery.TryComp(uid, out var ownPhysicsComponent) &&
            _fixturesQuery.TryComp(uid, out var fixturesComponent))
        {
            var worldBounds = _physicsSystem.GetWorldAABB(uid, fixturesComponent, ownPhysicsComponent, transformComponent);
            AddLeaving(elevationComponent.Above, ref above, worldBounds, ref leaving);
            AddLeaving(elevationComponent.Leaving, ref above, worldBounds, ref leaving);
        }

        // On a slope the height changes as it walks, with nothing else changing.
        if (SameSurfaces(elevationComponent.Above, ref above) &&
            SameSurfaces(elevationComponent.Leaving, ref leaving) &&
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

        elevationComponent.Leaving.Clear();
        foreach (var surfaceUid in leaving)
            elevationComponent.Leaving.Add(surfaceUid);

        elevationComponent.Height = height;

        if (newlyAbove)
            _dropContactsQueue.Add(uid);

        DirtyAndRaise(uid, elevationComponent);
    }

    private void DirtyAndRaise(EntityUid uid, KsElevationComponent elevationComponent)
    {
        Dirty(uid, elevationComponent);

        var changedEvent = new KsElevationChangedEvent();
        RaiseLocalEvent(uid, ref changedEvent);
    }

    /// <param name="surfaceHeight">How high <paramref name="surface"/> is where <paramref name="uid"/> is.</param>
    /// <param name="reachHeight">How high <paramref name="uid"/> could get onto from where it was (<see cref="GetReachHeight"/>).</param>
    private bool IsOnTop(
        EntityUid uid,
        Entity<KsElevationSurfaceComponent> surface,
        float surfaceHeight,
        float reachHeight,
        KsElevationComponent? elevationComponent,
        Arrival arrival,
        TransformComponent transformComponent,
        ref Vector2? worldPosition)
    {
        var wasOnTop = elevationComponent != null && elevationComponent.Above.Contains(surface);

        // In it, and only while still in it: never slid into, and a mob beside a diagonal one isn't on it.
        if (surface.Comp.Solid)
        {
            if (arrival == Arrival.Slid && !wasOnTop)
                return false;

            worldPosition ??= _transformSystem.GetWorldPosition(transformComponent);
            return IsInside(surface, worldPosition.Value);
        }

        if (surface.Comp.Steps)
            return true;

        if (arrival != Arrival.PutThere && wasOnTop)
            return true;

        return arrival switch
        {
            Arrival.PutThere => true,
            Arrival.BuiltOver => false,
            _ => _thrownItemQuery.HasComp(uid) || CanStepOnto(uid, surface, surfaceHeight, reachHeight),
        };
    }

    /// <summary>
    ///     Whether <paramref name="worldPosition"/> is inside one of <paramref name="surface"/>'s hard fixtures: deeper in
    ///         it than anything only touching it, or pressed against it, ever is.
    /// </summary>
    private bool IsInside(EntityUid surface, Vector2 worldPosition)
    {
        if (!_fixturesQuery.TryComp(surface, out var fixturesComponent))
            return false;

        var physicsTransform = _physicsSystem.GetPhysicsTransform(surface);
        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (fixture.Hard && _fixtureSystem.TestPoint(fixture.Shape, physicsTransform, worldPosition))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a body could collide with <paramref name="surfaceUid"/> at all, by their collision layers and masks.
    /// </summary>
    private bool CanCollide(PhysicsComponent? physicsComponent, EntityUid surfaceUid)
    {
        if (physicsComponent == null || !_physicsQuery.TryComp(surfaceUid, out var surfacePhysicsComponent))
            return false;

        return (physicsComponent.CollisionMask & surfacePhysicsComponent.CollisionLayer) != 0 ||
               (surfacePhysicsComponent.CollisionMask & physicsComponent.CollisionLayer) != 0;
    }

    private bool CanStepOnto(EntityUid uid, Entity<KsElevationSurfaceComponent> surface, float surfaceHeight, float reachHeight)
    {
        if (_climbingQuery.TryComp(uid, out var climbingComponent) &&
            climbingComponent.IsClimbing &&
            _climbableQuery.HasComp(surface))
        {
            return true;
        }

        return reachHeight >= surfaceHeight;
    }

    /// <summary>
    ///     Adds to <paramref name="leaving"/> each of <paramref name="surfaces"/> that it is no longer on top of but still
    ///         overlaps. Never a solid one: out of it is off it.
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
                !_surfaceQuery.TryComp(surfaceUid, out var surfaceComponent) ||
                surfaceComponent.Solid ||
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
    ///         (<see cref="OnElevationPreventCollide"/>), but one there already, as with an item lying against a wall it
    ///         is then put into, would keep pushing it out.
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
