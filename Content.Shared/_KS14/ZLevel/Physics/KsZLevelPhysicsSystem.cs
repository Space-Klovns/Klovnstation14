using System.Numerics;
using Content.Shared._KS14.CCVar;
using Content.Shared.Gravity;
using Content.Shared.Throwing;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.ZLevel.Physics;

/// <summary>
///     Vertical cross-z-level movement: entities transit up and down a z-level stack under gravity or their
///         own momentum, and land on whatever floor plane stops them.
///     Rising is not a separate code path — it is the same integration with a positive
///         <see cref="KsZLevelTransitComponent.VerticalVelocity"/>.
/// </summary>
public sealed partial class KsZLevelPhysicsSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsZLevelLandingSystem _landingSystem = default!;
    [Dependency] private KsZLevelSystem _zLevelSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedGravitySystem _gravitySystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<GravityComponent> _gravityQuery = default!;
    [Dependency] private EntityQuery<KsPendingZLevelTransitComponent> _pendingTransitQuery = default!;
    [Dependency] private EntityQuery<KsZLevelTransitComponent> _transitQuery = default!;
    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     Safety net only. Terminal velocity keeps a transit to a single floor plane crossing per tick at any
    ///         sane cvar values, so this loop normally runs exactly once.
    /// </summary>
    private const int MaxCrossingsPerTick = 8;

    /// <summary>
    ///     How wide a box <see cref="HasGravityAt"/> looks in when nothing is directly underfoot.
    /// </summary>
    /// <remarks>
    ///     A shaft is a hole, so what is wanted is the station the hole is cut through rather than anything at
    ///         the position itself. One tile is enough to find it and small enough that a station's gravity
    ///         does not reach a shaft floating well clear of it.
    /// </remarks>
    private const float GravitySearchSize = 1f;

    // Not readonly: FindGridsIntersecting takes it by ref so that it can grow or replace the list itself.
    private List<Entity<MapGridComponent>> _gravityGrids = [];

    /// <summary>
    ///     Entities whose eligibility to start transiting is checked on the next update.
    /// </summary>
    /// <remarks>
    ///     Every trigger that fills this fires from inside somebody else's transform or physics work, and
    ///         starting a transit moves the entity to another map. Doing that synchronously is reentrant
    ///         transform mutation, and at its worst it happens inside GridFixtureSystem's split - which creates
    ///         grid entities and reparents everything off the old grid while its own iteration and the
    ///         broadphase are still mid-flight. Editing a lot of tiles at once on a z-level grid is the ordinary
    ///         way to reach that, and it took the server down outright rather than throwing something catchable.
    /// </remarks>
    private readonly HashSet<EntityUid> _pendingTransitChecks = [];
    private readonly List<EntityUid> _drainedTransitChecks = [];

    private float _transitGravity;
    private float _transitTerminalVelocity;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.ZLevelTransitGravity, value => _transitGravity = value, true);
        Subs.CVar(_configurationManager, KsCCVars.ZLevelTransitTerminalVelocity, value => _transitTerminalVelocity = value, true);
    }

    #region Triggers

    [SubscribeLocalEvent]
    private void OnWeightlessnessChanged(Entity<KsPendingZLevelTransitComponent> entity, ref WeightlessnessChangedEvent args)
    {
        if (args.Weightless)
            return;

        _pendingTransitChecks.Add(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnBodyStatusChanged(Entity<KsPendingZLevelTransitComponent> entity, ref PhysicsBodyStatusChangedEvent args)
    {
        if (args.NewStatus == BodyStatus.InAir)
            return;

        _pendingTransitChecks.Add(entity.Owner);
    }

    [SubscribeLocalEvent(after: [typeof(Shared.Movement.Systems.SharedJetpackSystem)])]
    private void OnPhysicsParentChanged(Entity<PhysicsComponent> entity, ref EntParentChangedMessage args)
    {
        if (_gameTiming.ApplyingState)
            return;

        // Crossing a floor plane re-parents the entity, which lands right back here. Without this the transit
        //      would restart — and so lose all of its speed — at every single z-level boundary.
        if (_transitQuery.HasComponent(entity.Owner))
            return;

        var transformComponent = args.Transform;
        if (entity.Comp.BodyStatus == BodyStatus.InAir ||
            _gravitySystem.IsWeightless(entity.Owner))
        {
            if (_zLevelSystem.TryGetZLevel((entity.Owner, transformComponent), out _))
                EnsureComp<KsPendingZLevelTransitComponent>(entity.Owner);
            else if (_pendingTransitQuery.TryGetComponent(entity.Owner, out var pendingTransitComponent))
                RemComp(entity.Owner, pendingTransitComponent);

            return;
        }

        _pendingTransitChecks.Add(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnPhysicsLand(Entity<PhysicsComponent> entity, ref LandEvent args)
    {
        _pendingTransitChecks.Add(entity.Owner);
    }

    /// <summary>
    ///     Being picked up mid-transit ends it, or the next crossing would teleport the entity straight out of
    ///         whatever is holding it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnInsertedIntoContainer(Entity<KsZLevelTransitComponent> entity, ref EntGotInsertedIntoContainerMessage args)
    {
        RemComp<KsZLevelTransitComponent>(entity.Owner);
    }

    #endregion

    /// <summary>
    ///     Keeps anything mid-transit physically where it is when the z-level it is falling through changes how
    ///         deep it is.
    /// </summary>
    /// <remarks>
    ///     Height is a fraction of Depth, so leaving it alone would teleport everything mid-fall: the same 0.5
    ///         means twice the distance above the floor once a z-level is twice as deep. Rescaling by the ratio
    ///         preserves the real height, and the entity simply has more or less of the fall left.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnZLevelDepthChanged(Entity<KsZLevelComponent> entity, ref KsZLevelDepthChangedEvent args)
    {
        var heightScale = args.PreviousDepth / args.Depth;

        var enumerator = EntityQueryEnumerator<KsZLevelTransitComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out var transitComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != entity.Owner)
                continue;

            // Clamped because making a z-level shallower can put something that was near its ceiling above it.
            SetTransit(
                (uid, transitComponent),
                Math.Clamp(transitComponent.Height * heightScale, 0f, 1f),
                transitComponent.VerticalVelocity
            );
        }
    }

    #region API

    /// <summary>
    ///     Whether this entity is currently moving vertically between z-levels.
    /// </summary>
    public bool IsInTransit(EntityUid uid)
    {
        return _transitQuery.HasComponent(uid);
    }

    /// <summary>
    ///     Starts vertical transit between z-levels, if the entity is on one and is not already transiting.
    /// </summary>
    /// <param name="initialVerticalVelocity">
    ///     Speed in z-levels per second: negative descends, positive ascends. Zero starts an unsupported entity
    ///         falling from rest.
    /// </param>
    /// <returns>Whether the entity is now in transit.</returns>
    public bool TryStartTransit(Entity<TransformComponent?> entity, float initialVerticalVelocity = 0f)
    {
        // The stack is built out of maps and floored with grids; neither is a thing that falls through it.
        // This is not hypothetical. Placing a tile in open space spawns a grid, and the parent change that
        //      comes with it lands straight in OnPhysicsParentChanged - grids carry a PhysicsComponent, are
        //      never weightless and are never InAir, so nothing above stopped them. A brand new grid has no
        //      tiles yet either, so it does not even read as standing on solid floor. It would start falling,
        //      taking the knockdown, collision veto and landing crush with it, and crush whatever was below
        //      using the grid's own world AABB.
        if (_mapGridQuery.HasComponent(entity.Owner) || _mapQuery.HasComponent(entity.Owner))
            return false;

        // Never restart an ongoing transit - that would throw away the speed it has built up - but a fresh
        //      push still adds to it, so something can be launched or slammed mid-fall.
        if (_transitQuery.TryGetComponent(entity.Owner, out var ongoingTransitComponent))
        {
            if (initialVerticalVelocity != 0f)
            {
                ongoingTransitComponent.VerticalVelocity += initialVerticalVelocity;
                Dirty(entity.Owner, ongoingTransitComponent);
            }

            return true;
        }

        if (!EntityManager.TransformQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        if (entity.Comp.MapID == MapId.Nullspace ||
            entity.Comp.Anchored ||
            _containerSystem.IsEntityInContainer(entity.Owner))
            return false;

        if (!_zLevelSystem.TryGetZLevel(entity, out _))
        {
            RemComp<KsPendingZLevelTransitComponent>(entity.Owner);
            return false;
        }

        // Standing on a solid floor with nothing pushing it upwards. A positive velocity skips this check, so
        //      anything can still be launched up off a floor.
        if (initialVerticalVelocity <= 0f &&
            _zLevelSystem.IsFloorSolidAt(entity.Comp.MapID, _transformSystem.GetWorldPosition(entity.Comp)))
            return false;

        var transitComponent = EnsureComp<KsZLevelTransitComponent>(entity.Owner);
        transitComponent.Height = 0f;
        transitComponent.VerticalVelocity = initialVerticalVelocity;
        Dirty(entity.Owner, transitComponent);

        RemComp<KsPendingZLevelTransitComponent>(entity.Owner);
        return true;
    }

    /// <summary>
    ///     Ends an entity's transit where it stands, without an impact.
    /// </summary>
    public void StopTransit(EntityUid uid)
    {
        RemComp<KsZLevelTransitComponent>(uid);
    }

    #endregion

    #region Integration

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Drained here, clear of the transform and physics work that queued them - but into a scratch list
        //      first. Starting a transit knocks the entity down and refreshes its movement, any of which can
        //      raise the very events that queue into the set, and adding to it mid-enumeration would throw
        //      straight back out of Update. Clearing before the loop also keeps anything queued during the
        //      drain for the next tick rather than dropping it.
        _drainedTransitChecks.Clear();
        _drainedTransitChecks.AddRange(_pendingTransitChecks);
        _pendingTransitChecks.Clear();

        foreach (var pendingUid in _drainedTransitChecks)
        {
            if (TerminatingOrDeleted(pendingUid))
                continue;

            TryStartTransit(pendingUid);
        }

        var enumerator = EntityQueryEnumerator<KsZLevelTransitComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out var transitComponent, out var transformComponent))
            UpdateTransit((uid, transitComponent, transformComponent), frameTime);
    }

    private void UpdateTransit(Entity<KsZLevelTransitComponent, TransformComponent> entity, float frameTime)
    {
        var uid = entity.Owner;
        var transitComponent = entity.Comp1;
        var transformComponent = entity.Comp2;

        // Nowhere for a height to mean anything.
        if (transformComponent.MapID == MapId.Nullspace ||
            _containerSystem.IsEntityInContainer(uid) ||
            !_zLevelSystem.TryGetZLevel((uid, transformComponent), out var zLevelEntity))
        {
            RemComp<KsZLevelTransitComponent>(uid);
            return;
        }

        var velocity = transitComponent.VerticalVelocity;
        var hasGravity = HasGravityAt(zLevelEntity.Value, transformComponent.MapID, _transformSystem.GetWorldPosition(transformComponent));

        // Without gravity where it is, the entity does not accelerate - but it keeps whatever momentum it
        //      already had, and can still cross z-levels on it.
        if (hasGravity)
        {
            velocity = Math.Clamp(
                velocity - _transitGravity * frameTime,
                -_transitTerminalVelocity,
                _transitTerminalVelocity
            );
        }

        if (velocity == 0f)
        {
            SettleWithoutMotion((uid, transitComponent), hasGravity);
            return;
        }

        // One unit of Height spans this z-level's Depth, so a deeper z-level takes proportionally longer to
        //      cross, and an entity builds up proportionally more speed crossing it.
        var height = transitComponent.Height + velocity * frameTime / GetDepth(zLevelEntity.Value);

        // Something may be occupying part of this z-level's gap - an elevator crossing it sits on a map of
        //      its own - and a floor plane is the only surface the fall itself knows about.
        if (height < transitComponent.Height &&
            TryLandOnObstruction(entity, zLevelEntity.Value, height, velocity))
            return;

        // Crossing is predicted, so a fall never stalls at a z-level boundary waiting on the server. That only
        //      works because the whole stack is replicated to the client and rebuilt as one object, so a
        //      slice's neighbours mean the same thing on both sides.
        for (var crossing = 0; crossing < MaxCrossingsPerTick && (height <= 0f || height >= 1f); crossing++)
        {
            if (!TryCrossSlice(entity, ref zLevelEntity, ref height, velocity))
                return;
        }

        SetTransit((uid, transitComponent), Math.Clamp(height, 0f, 1f), velocity);
    }

    /// <summary>
    ///     What becomes of a transit with no speed left: it ends if there is no gravity to start it moving again.
    /// </summary>
    private void SettleWithoutMotion(Entity<KsZLevelTransitComponent> entity, bool hasGravity)
    {
        // Nothing is left to move it: no speed of its own, and no gravity here to lend it any. Ending the
        //      transit matters because a transiting entity is knocked down, cannot move itself and collides
        //      with nothing - a weightless entity resting against a ceiling would be stuck like that for
        //      good. The pending marker is what starts it falling again if gravity ever comes back.
        if (!hasGravity)
        {
            EnsureComp<KsPendingZLevelTransitComponent>(entity.Owner);
            RemComp<KsZLevelTransitComponent>(entity.Owner);
            return;
        }

        // Momentarily stationary at the top of an arc. Written back rather than dropped, so the next tick
        //      integrates from this zero instead of from the speed gravity just cancelled out.
        SetTransit(entity, entity.Comp.Height, velocity: 0f);
    }

    /// <summary>
    ///     Takes an entity whose height has run past its slice over the boundary into the next one, or stops it
    ///         against whatever solid is there.
    /// </summary>
    /// <param name="zLevelEntity">The slice it is in, replaced by the one it enters.</param>
    /// <param name="height">Its height in that slice, replaced by its height in the one it enters.</param>
    /// <returns>Whether it crossed and is still travelling.</returns>
    private bool TryCrossSlice(
        Entity<KsZLevelTransitComponent, TransformComponent> entity,
        ref Entity<KsZLevelComponent>? zLevelEntity,
        ref float height,
        float velocity)
    {
        var rising = height >= 1f;
        var worldPosition = _transformSystem.GetWorldPosition(entity.Comp2);

        if (!TryGetOpenSlice(zLevelEntity!.Value, entity.Comp2.MapID, worldPosition, rising, out var targetEntity))
        {
            Impact((entity.Owner, entity.Comp1), rising, velocity);
            return false;
        }

        var (targetUid, targetZLevelComponent, targetMapComponent) = targetEntity;
        var oldZLevelEntity = zLevelEntity.Value;
        var overshoot = (rising ? height - 1f : height) * GetDepth(oldZLevelEntity);
        var entryHeight = GetEntryHeight(oldZLevelEntity.Owner, (targetUid, targetZLevelComponent), rising);

        zLevelEntity = (targetUid, targetZLevelComponent);

        _transformSystem.SetMapCoordinates(
            entity.Owner,
            new MapCoordinates(worldPosition, targetMapComponent.MapId)
        );

        // Renormalise into the new slice's own Depth, keeping the sub-tick overshoot.
        height = entryHeight + overshoot / GetDepth((targetUid, targetZLevelComponent));

        var changedEvent = new KsZLevelChangedEvent(oldZLevelEntity.Owner, targetUid, rising);
        RaiseLocalEvent(entity.Owner, ref changedEvent);

        return !TerminatingOrDeleted(entity.Owner);
    }

    /// <summary>
    ///     The slice above or below this one, if there is one and no floor in between at this position.
    /// </summary>
    private bool TryGetOpenSlice(
        Entity<KsZLevelComponent> zLevelEntity,
        MapId mapId,
        Vector2 worldPosition,
        bool rising,
        out Entity<KsZLevelComponent, MapComponent> targetEntity)
    {
        targetEntity = default;

        // Slices rather than z-levels, because the airspace above a z-level is divided between whatever
        //      is crossing it - so the thing below a faller may be the roof of a moving platform rather
        //      than the floor.
        // A stack is rebuilt wholesale from network state, so a member can briefly be an entity that is not
        //      a map at all. Treating that as "nothing that way" stops the transit against it for a frame,
        //      which the next state fixes; asking for the component outright would throw out of Update.
        // Nothing that way counts as solid, so the bottom of a stack is a floor and the top is a ceiling.
        if (!_zLevelSystem.TryGetAdjacentFallSlice(zLevelEntity, rising, out var target) ||
            !_mapQuery.TryGetComponent(target.Value.Owner, out var targetMapComponent))
            return false;

        // The floor plane being crossed always belongs to the lower of the two slices: our own floor on
        //      the way down, and the one above's floor — our ceiling — on the way up.
        if (_zLevelSystem.IsFloorSolidAt(rising ? targetMapComponent.MapId : mapId, worldPosition))
            return false;

        targetEntity = (target.Value.Owner, target.Value.Comp, targetMapComponent);
        return true;
    }

    /// <summary>
    ///     Where the boundary just crossed sits in the slice being entered, as a height in it.
    /// </summary>
    /// <remarks>
    ///     Ordinarily its very top or bottom, but dropping off a platform onto the z-level it is anchored to
    ///         leaves the faller part way up that z-level's airspace rather than at the top of it.
    /// </remarks>
    private float GetEntryHeight(EntityUid departedUid, Entity<KsZLevelComponent> targetEntity, bool rising)
    {
        if (rising)
            return 0f;

        if (_zLevelSystem.GetSlicePlaneAltitude(targetEntity.Owner) > 0f)
            return 1f;

        var departedAltitude = _zLevelSystem.GetSlicePlaneAltitude(departedUid);
        return departedAltitude > 0f
            ? Math.Clamp(departedAltitude / GetDepth(targetEntity), 0f, 1f)
            : 1f;
    }

    /// <summary>
    ///     Lands a descending entity on anything occupying the part of the gap it is passing through.
    /// </summary>
    /// <remarks>
    ///     The entity is moved onto the answering map and landed at its floor plane, which is what puts
    ///         someone who dropped down a shaft onto the roof of the elevator that happened to be passing
    ///         rather than through it. Grid traversal then parents them to whatever they came down on, so
    ///         they ride it from there.
    ///     Only a descent asks. A lift rising into something falling is not a landing and is left to the
    ///         ordinary crush on arrival.
    /// </remarks>
    /// <returns>Whether the entity landed on something.</returns>
    private bool TryLandOnObstruction(
        Entity<KsZLevelTransitComponent, TransformComponent> entity,
        Entity<KsZLevelComponent> zLevelEntity,
        float height,
        float velocity)
    {
        var worldPosition = _transformSystem.GetWorldPosition(entity.Comp2);

        var obstructionEvent = new KsZLevelTransitObstructionEvent(
            zLevelEntity.Owner,
            entity.Comp2.MapID,
            worldPosition,
            entity.Comp1.Height,
            height
        );

        RaiseLocalEvent(ref obstructionEvent);

        if (obstructionEvent.LandingMapUid is not { } landingMapUid ||
            !_mapQuery.TryGetComponent(landingMapUid, out var landingMapComponent))
            return false;

        _transformSystem.SetMapCoordinates(
            entity.Owner,
            new MapCoordinates(worldPosition, landingMapComponent.MapId)
        );

        if (TerminatingOrDeleted(entity.Owner))
            return true;

        // The landing map's own floor plane is the surface that was hit, so from its point of view this is
        //      an ordinary landing and everything that follows one - the thud, the damage, the crush - is
        //      the ordinary path.
        var changedEvent = new KsZLevelChangedEvent(zLevelEntity.Owner, landingMapUid, false);
        RaiseLocalEvent(entity.Owner, ref changedEvent);

        if (TerminatingOrDeleted(entity.Owner))
            return true;

        Impact((entity.Owner, entity.Comp1), rising: false, velocity);
        return true;
    }

    /// <summary>
    ///     Stops an entity against a floor, which it lands on, or against a ceiling, which it only bumps into.
    /// </summary>
    private void Impact(Entity<KsZLevelTransitComponent> entity, bool rising, float velocity)
    {
        SetTransit(entity, rising ? 1f : 0f, velocity: 0f);

        // Bumped its head. Gravity pulls it back down next tick, or it rests against the ceiling — either way
        //      it is not on a floor, so it stays in transit.
        if (rising)
            return;

        // Guarded: nothing about transiting requires a body, and Resolve logs an error rather than shrugging.
        if (_physicsQuery.TryGetComponent(entity.Owner, out var physicsComponent))
            _physicsSystem.WakeBody(entity.Owner, body: physicsComponent);

        _landingSystem.Land(entity.Owner, MathF.Abs(velocity));
    }

    private void SetTransit(Entity<KsZLevelTransitComponent> entity, float height, float velocity)
    {
        entity.Comp.Height = height;
        entity.Comp.VerticalVelocity = velocity;

        // Dirtying on the client too is load-bearing: it is what puts the component in the modified set, so the
        //      engine restores the last server state before re-predicting instead of integrating twice.
        Dirty(entity);
    }

    #endregion

    /// <summary>
    ///     Whether gravity applies where the entity actually is, rather than merely on the z-level it is on:
    ///         the grid under this world position if it has gravity, otherwise the z-level's own map.
    /// </summary>
    /// <remarks>
    ///     Deliberately spatial, and deliberately not
    ///         <see cref="SharedGravitySystem.EntityGridOrMapHaveGravity"/>, which reads the grid the entity is
    ///         parented to. A falling entity is by definition over a hole, so it is usually parented to the map
    ///         rather than to the grid it is falling through - and a shaft inside a station with gravity should
    ///         still pull it down.
    /// </remarks>
    private bool HasGravityAt(Entity<KsZLevelComponent> zLevelEntity, MapId mapId, Vector2 worldPosition)
    {
        if (_mapSystem.TryFindGridAt(mapId, worldPosition, out var gridUid, out _) &&
            _gravityQuery.TryGetComponent(gridUid, out var gridGravityComponent) &&
            gridGravityComponent.Enabled)
            return true;

        if (_gravityQuery.TryGetComponent(zLevelEntity.Owner, out var mapGravityComponent) &&
            mapGravityComponent.Enabled)
            return true;

        // TryFindGridAt wants a tile, and a shaft is a hole - so the station the shaft is cut through is
        //      never the grid "at" a falling entity, and neither is anything else. Without this, a station
        //      whose gravity comes from a generator on its grid rather than from its map has no gravity
        //      anywhere in any of its shafts, and everything dropped down one drifts at whatever speed it
        //      happened to set off with instead of falling.
        // Checked by bounds rather than by tile for exactly that reason, and only once the two cheap
        //      answers above have failed.
        _gravityGrids.Clear();
        _mapSystem.FindGridsIntersecting(
            mapId,
            Box2.CenteredAround(worldPosition, new Vector2(GravitySearchSize, GravitySearchSize)),
            ref _gravityGrids,
            approx: true,
            includeMap: false
        );

        foreach (var gridEntity in _gravityGrids)
        {
            if (_gravityQuery.TryGetComponent(gridEntity.Owner, out var nearbyGravityComponent) &&
                nearbyGravityComponent.Enabled)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     How far this z-level's floor plane sits below the floor plane above it. Never zero, so it is always
    ///         safe to divide by.
    /// </summary>
    private static float GetDepth(Entity<KsZLevelComponent> zLevelEntity)
    {
        return MathF.Max(zLevelEntity.Comp.Depth, KsZLevelSystem.MinimumDepth);
    }
}
