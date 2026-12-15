using System.Numerics;
using Content.Shared.Climbing.Components;
using Content.Shared.Item;
using Content.Shared.Throwing;
using Robust.Shared.Collections;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;
using Robust.Shared.Map.Components;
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
///             surface built where it already is doesn't lift it. A <see cref="KsElevationSurfaceKind.Solid"/>
///             surface is only ever under something whose middle is inside it, so nothing walks along walls or through
///             the solid half of a diagonal one.
///     </para>
///     <para>
///         Only items and climbers are tracked, and items only against surfaces they would collide with.
///     </para>
///     <para>
///         This is the predicted rule, run as each one moves. Refreshing what is on a tile when a surface is built on
///             it or removed is the server's alone (<c>Content.Server._KS14.Elevation.KsElevationSystem</c>): the
///             client is sent what came of it.
///     </para>
/// </remarks>
public abstract partial class KsSharedElevationSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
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
    ///     How something came to be on a surface's tile.
    /// </summary>
    protected enum Arrival : byte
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
    ///     Whether <paramref name="uid"/>'s place on surfaces is tracked at all: items and climbers are.
    /// </summary>
    protected bool IsTracked(EntityUid uid)
    {
        return _itemQuery.HasComp(uid) || _climbingQuery.HasComp(uid);
    }

    /// <summary>
    /// Removes references before a surface is deleted, so network state never contains deleted entities.
    /// The queued tile refresh recalculates the remaining height outside the grid teardown callback.
    /// </summary>
    protected void ForgetDeletedSurface(EntityUid surface)
    {
        var query = AllEntityQuery<KsElevationComponent>();
        while (query.MoveNext(out var uid, out var elevation))
        {
            if (TerminatingOrDeleted(uid))
                continue;

            var removedAbove = elevation.Above.Remove(surface);
            var removedLeaving = elevation.Leaving.Remove(surface);
            if (!removedAbove && !removedLeaving)
                continue;

            if (elevation.Above.Count == 0)
                elevation.Height = 0f;

            Dirty(uid, elevation);
        }
    }

    /// <summary>
    ///     A climber is drawn raised on any surface; an item cares only about those it would collide with.
    /// </summary>
    private bool SeesEverySurface(EntityUid uid)
    {
        return _climbingQuery.HasComp(uid);
    }

    [SubscribeLocalEvent]
    private void OnElevationGetState(Entity<KsElevationComponent> entity, ref ComponentGetState args)
    {
        args.State = new KsElevationComponentState(
            GetExistingNetEntities(entity.Comp.Above),
            GetExistingNetEntities(entity.Comp.Leaving),
            entity.Comp.Height);
    }

    /// <summary>
    ///     A surface deleted since the last refresh is left out: the refresh of its tile is queued, so the lists can hold
    ///         one when the state is sent.
    /// </summary>
    private List<NetEntity> GetExistingNetEntities(List<EntityUid> surfaces)
    {
        var netSurfaces = new List<NetEntity>(surfaces.Count);
        foreach (var surfaceUid in surfaces)
        {
            if (TryGetNetEntity(surfaceUid, out var netSurface))
                netSurfaces.Add(netSurface.Value);
        }

        return netSurfaces;
    }

    [SubscribeLocalEvent]
    private void OnElevationHandleState(Entity<KsElevationComponent> entity, ref ComponentHandleState args)
    {
        if (args.Current is not KsElevationComponentState state)
            return;

        EnsureEntityList<KsElevationComponent>(state.Above, entity, entity.Comp.Above);
        EnsureEntityList<KsElevationComponent>(state.Leaving, entity, entity.Comp.Leaving);
        entity.Comp.Height = state.Height;

        var changedEvent = new KsElevationChangedEvent();
        RaiseLocalEvent(entity, ref changedEvent);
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

    /// <remarks>
    ///     An item that climbs is refreshed as an item, once.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnClimbingMapInit(Entity<ClimbingComponent> entity, ref MapInitEvent args)
    {
        if (!_itemQuery.HasComp(entity))
            Refresh(entity.Owner, Arrival.PutThere);
    }

    [SubscribeLocalEvent]
    private void OnItemMove(Entity<ItemComponent> entity, ref MoveEvent args)
    {
        if (!args.OnlyRotation)
            OnTrackedMove(entity.Owner, ref args);
    }

    /// <remarks>
    ///     An item that climbs is refreshed as an item, once.
    /// </remarks>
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
            surfaceComponent.Kind != KsElevationSurfaceKind.Solid &&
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
            if (_surfaceQuery.TryComp(surfaceUid, out var surfaceComponent) && surfaceComponent.Kind == KsElevationSurfaceKind.Steps)
                height = MathF.Max(height, surfaceComponent.Height);
        }

        return height;
    }

    /// <summary>
    ///     How high <paramref name="surface"/> is at <paramref name="worldPosition"/> on its tile, or null where a
    ///         slope (<see cref="KsElevationSurfaceComponent.RampStart"/>) hasn't started yet.
    /// </summary>
    private float? GetHeightAt(Entity<KsElevationSurfaceComponent> surface, Vector2 worldPosition)
    {
        if (surface.Comp.RampStart is not { } rampStart)
            return surface.Comp.Height;

        var (center, rotation) = _transformSystem.GetWorldPositionRotation(surface);
        var along = Vector2.Dot(worldPosition - center, rotation.ToWorldVec());
        var start = MathF.Min(rampStart, 0.49f);
        if (along < start)
            return null;

        return surface.Comp.Height * Math.Clamp((along - start) / (0.5f - start), 0f, 1f);
    }

    /// <summary>
    ///     Works out what <paramref name="uid"/> is on top of now, keeping what it already was for every surface still on
    ///         its tile, unless it was <see cref="Arrival.PutThere"/> again.
    /// </summary>
    protected void Refresh(EntityUid uid, Arrival arrival)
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
        var height = inContainer ? 0f : GatherAbove((uid, transformComponent), elevationComponent, arrival, ref above);

        // Not on anything, and wasn't: nothing to do, which is every move of nearly everything.
        if (above.Count == 0 && !wasAnywhere)
            return;

        elevationComponent ??= EnsureComp<KsElevationComponent>(uid);

        var leaving = new ValueList<EntityUid>();
        if (wasAnywhere &&
            !inContainer &&
            _physicsQuery.TryComp(uid, out var physicsComponent) &&
            _fixturesQuery.TryComp(uid, out var fixturesComponent))
        {
            var worldBounds = _physicsSystem.GetWorldAABB(uid, fixturesComponent, physicsComponent, transformComponent);
            AddLeaving(elevationComponent.Above, ref above, worldBounds, ref leaving);
            AddLeaving(elevationComponent.Leaving, ref above, worldBounds, ref leaving);
        }

        Commit((uid, elevationComponent), ref above, ref leaving, height);
    }

    /// <summary>
    ///     Adds to <paramref name="above"/> each surface on <paramref name="entity"/>'s tile it is on top of now.
    /// </summary>
    /// <returns>How high the highest of them is where it is.</returns>
    private float GatherAbove(
        Entity<TransformComponent> entity,
        KsElevationComponent? elevationComponent,
        Arrival arrival,
        ref ValueList<EntityUid> above)
    {
        var (uid, transformComponent) = entity;
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return 0f;

        var height = 0f;
        var everySurface = SeesEverySurface(uid);
        var physicsComponent = _physicsQuery.CompOrNull(uid);
        var reachHeight = elevationComponent == null ? 0f : GetReachHeight(elevationComponent);
        Vector2? worldPosition = null;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        var anchoredEnumerator = _mapSystem.GetAnchoredEntitiesEnumerator(gridUid, gridComponent, tile);
        while (anchoredEnumerator.MoveNext(out var anchoredUid))
        {
            if (anchoredUid == uid || !_surfaceQuery.TryComp(anchoredUid, out var surfaceComponent))
                continue;

            var surface = new Entity<KsElevationSurfaceComponent>(anchoredUid.Value, surfaceComponent);
            if (!everySurface && !CanCollide(physicsComponent, surface))
                continue;

            // Once, for the first surface found on the tile: most tiles have none.
            worldPosition ??= _transformSystem.GetWorldPosition(transformComponent);

            // Behind where a slope starts: floor.
            if (GetHeightAt(surface, worldPosition.Value) is not { } surfaceHeight)
                continue;

            var wasOnTop = elevationComponent != null && elevationComponent.Above.Contains(surface);
            if (!IsOnTop(uid, surface, surfaceHeight, reachHeight, wasOnTop, arrival, worldPosition.Value))
                continue;

            above.Add(surface);
            height = MathF.Max(height, surfaceHeight);
        }

        return height;
    }

    /// <summary>
    ///     Stores what <paramref name="entity"/> is on top of and stepping off, if anything changed, and tells the client
    ///         and the rest of the game.
    /// </summary>
    private void Commit(
        Entity<KsElevationComponent> entity,
        ref ValueList<EntityUid> above,
        ref ValueList<EntityUid> leaving,
        float height)
    {
        var elevationComponent = entity.Comp;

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
            _dropContactsQueue.Add(entity);

        Dirty(entity);

        var changedEvent = new KsElevationChangedEvent();
        RaiseLocalEvent(entity, ref changedEvent);
    }

    /// <param name="surfaceHeight">How high <paramref name="surface"/> is where <paramref name="uid"/> is.</param>
    /// <param name="reachHeight">How high <paramref name="uid"/> could get onto from where it was (<see cref="GetReachHeight"/>).</param>
    /// <param name="wasOnTop">Whether it was on top of <paramref name="surface"/> before this move.</param>
    private bool IsOnTop(
        EntityUid uid,
        Entity<KsElevationSurfaceComponent> surface,
        float surfaceHeight,
        float reachHeight,
        bool wasOnTop,
        Arrival arrival,
        Vector2 worldPosition)
    {
        switch (surface.Comp.Kind)
        {
            // In it, and only while still in it: never slid into, and a mob beside a diagonal one isn't on it.
            case KsElevationSurfaceKind.Solid:
                return (arrival != Arrival.Slid || wasOnTop) && IsInside(surface, worldPosition);

            case KsElevationSurfaceKind.Steps:
                return true;

            default:
                return arrival switch
                {
                    Arrival.PutThere => true,
                    Arrival.BuiltOver => wasOnTop,
                    _ => wasOnTop || _thrownItemQuery.HasComp(uid) || CanStepOnto(uid, surface, surfaceHeight, reachHeight),
                };
        }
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
                surfaceComponent.Kind == KsElevationSurfaceKind.Solid ||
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
