using Content.Shared.Movement.Components;
using Content.Server.Movement.Components;
using Content.Server.Movement.Systems;
using Content.Shared._KS14.Projectiles;
using Content.Shared._KS14.RayCollision;
using Content.Shared._Trauma.Projectiles;
using Content.Shared.Eye;
using Content.Shared.Projectiles;
using Content.Shared.Trigger.Components.Triggers;
using Content.Shared.Trigger.Systems;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Events;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;
using System.Numerics;

namespace Content.Server._KS14.Projectiles;

/// <summary>
/// Compensates physical projectiles for network lag by spawning a temporary, invisible physics "ghost"
/// at each nearby <see cref="LagCompensationComponent"/> entity's rewound position - where they actually
/// were when the shooter's client fired. The ghost carries a copy of the target's hitbox and, via
/// <see cref="PreventCollideEvent"/>, only ever collides with the one projectile it was spawned for; when
/// real physics lands that collision, the hit is redirected onto the real target via
/// <see cref="PredictedProjectileSystem.DoHit"/>. Travel time, obstruction by walls, and hitting the
/// closest thing first all fall out of normal physics simulation instead of being reimplemented by hand.
/// Each ghost is re-rewound every tick so it stays a constant lag-duration behind its real target instead
/// of staying frozen at the position it was spawned at, keeping it accurate for the whole projectile flight.
/// Only covers physical projectiles; hitscan has its own path (<see cref="Content.Server._KS14.Weapons.Hitscan.KsHitscanLagCompensationSystem"/>).
/// </summary>
public sealed partial class LagCompProjectileSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private PredictedProjectileSystem _projectile = default!;
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private FixtureSystem _fixtures = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private TriggerSystem _triggerSystem = default!;
    [Dependency] private VisibilitySystem _visibilitySystem = default!;
    [Dependency] private KsRayCollisionSystem _ksRayCollisionSystem = default!;

    [Dependency] private EntityQuery<LagCompensationComponent> _lagCompensationQuery = default;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default;
    [Dependency] private EntityQuery<LagCompensationGhostComponent> _ghostQuery = default;
    [Dependency] private EntityQuery<EmbeddableProjectileComponent> _embeddableQuery = default;

    private const string GhostFixtureId = "lag-compensation-ghost";

    // Generous upper bound on mob hitbox radii, padding the broadphase lookup so a target whose center sits
    // just past the max dodge distance isn't missed even though its hitbox still overlaps that point.
    public const float MaxHitboxRadius = 2.5f;

    // The least the search assumes a mob could have moved per second of the lag window: base sprint speed (see
    //      MovementSpeedModifierComponent.DefaultBaseSprintSpeed). Not lower even when every mob is slow now, since a mob
    //      slowed by the hit that's being compensated for was still moving at full speed during the window.
    private const float MinCompensationSpeed = MovementSpeedModifierComponent.DefaultBaseSprintSpeed;

    // Safety net in case a ghost is somehow never resolved by a collision or projectile cleanup.
    private const float GhostLifetime = 7f;

    /// <summary>
    /// Used in place of the shooter's ping, when set: for integration tests, whose channels report a ping of zero, to
    /// take a real shot through the whole path.
    /// </summary>
    [ViewVariables]
    public TimeSpan? LagDurationOverride;

    public override void Initialize()
    {
        base.Initialize();

        // Ghosts are re-rewound in our own Update() by teleporting their transform every tick. If that ran
        // after the physics step instead of before it, each ghost's fresh position wouldn't take effect until
        // the *following* tick's broadphase/contact pass - a permanent one-tick lag behind where it should be,
        // which is significant against a fast-moving target and a direct contributor to missed hits.
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));

        // The look ahead of each round (KsRayCollisionSystem) asks where this tick's ghosts are: they are moved first.
        UpdatesBefore.Add(typeof(KsRayCollisionSystem));
    }

    [SubscribeLocalEvent]
    private void OnShotProjectile(ref PlayerShotProjectileEvent args)
    {
        var projectileUid = args.Projectile;
        var shooterUid = args.User;

        // The lag of whoever shot it before (an arrow is shot again and again) is not this shot's.
        RemComp<LagCompensatingProjectileComponent>(projectileUid);

        // A mech shoots as itself, and is piloted by the player whose shot it is.
        if (_gunSystem.KsGetPredictingUser(shooterUid) is not { } predictingUid ||
            !_lagCompensationQuery.HasComp(predictingUid))
            return;

        // Only a real player's shot needs compensating - NPCs/turrets simulate entirely server-side already,
        // so there's no client round trip to correct for. This also gives us that player's session, which is
        // the only server-trusted source of latency we have (see the CurTime comment below).
        if (!_playerManager.TryGetSessionByEntity(predictingUid, out var shooterSession))
            return;

        // IMPORTANT: a client-sent IGameTiming.CurTime is NOT comparable to the server's. RobustToolbox
        // deliberately runs the client's tick counter (and thus CurTime) ahead of the server's last-confirmed
        // tick, by a margin derived from that same client's ping, purely so predicted input arrives roughly
        // when the server needs it - it is not a synchronized wall clock. Diffing a client-reported CurTime
        // against server CurTime therefore doesn't measure this shot's actual one-way lag; it usually comes
        // out at or below zero for ordinary connections, which silently disabled compensation entirely.
        // Ping is the same (server-trusted, if coarse) estimate LagCompensationSystem's own melee/hitscan
        // rewind already relies on for exactly this reason.
        var lagDuration = LagDurationOverride ?? TimeSpan.FromMilliseconds(shooterSession.Ping * 1.5); // Use 1.5 due to the trip buffer.
        if (lagDuration > LagCompensationSystem.BufferTime)
            lagDuration = LagCompensationSystem.BufferTime;

        CompensateProjectile(projectileUid, shooterUid, lagDuration);
    }

    /// <summary>
    /// Spawns compensation ghosts for <paramref name="projectileUid"/> as though <paramref name="shooterUid"/>
    /// fired it <paramref name="lagDuration"/> ago. <see cref="OnShotProjectile"/> derives that duration from the
    /// shooter's ping; this is the entry point for anything that knows it by other means - integration tests
    /// especially, whose net channels always report a ping of zero and so never reach here on their own.
    /// </summary>
    public void CompensateProjectile(EntityUid projectileUid, EntityUid shooterUid, TimeSpan lagDuration)
    {
        if (!_physicsQuery.TryComp(projectileUid, out var projectilePhysicsComponent) ||
            !_xformQuery.TryComp(projectileUid, out var projectileTransformComponent))
        {
            return;
        }

        var projectileSpeed = projectilePhysicsComponent.LinearVelocity.Length();
        if (projectileSpeed <= 0f)
            return;

        var lagSeconds = (float)lagDuration.TotalSeconds;
        if (lagSeconds <= 0f)
            return;

        var projectileOrigin = _transform.GetMapCoordinates(projectileTransformComponent);
        if (projectileOrigin.MapId == MapId.Nullspace)
            return;

        EnsureComp<LagCompensatingProjectileComponent>(projectileUid).LagDuration = lagDuration;

        // How far the target could plausibly have moved during the lag window - not how far the projectile
        // could have flown, since that's what actually determines how far a dodge could have carried them.
        var maxDodgeDistance = Math.Min(projectileSpeed, GetMaxCompensationSpeed(projectileOrigin.MapId, shooterUid)) * lagSeconds;
        var projectileDirection = projectilePhysicsComponent.LinearVelocity / projectileSpeed;

        SpawnCompensationGhosts(projectileUid, shooterUid, projectileOrigin, projectileDirection, projectileSpeed, maxDodgeDistance, lagDuration);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var currentTime = _timing.CurTime;
        var enumerator = EntityQueryEnumerator<LagCompensationGhostComponent, TransformComponent>();

        while (enumerator.MoveNext(out var ghostUid, out var ghostComponent, out var ghostTransformComponent))
        {
            UpdateGhostPosition((ghostUid, ghostComponent), ghostTransformComponent, currentTime);
        }
    }

    /// <summary>
    /// Re-rewinds a live ghost to stay <see cref="LagCompensationGhostComponent.LagDuration"/> behind its
    /// real target's recorded position, instead of leaving it frozen at its spawn-time snapshot. Keeps the
    /// ghost accurate across the projectile's whole flight, however long that takes.
    /// </summary>
    private void UpdateGhostPosition(Entity<LagCompensationGhostComponent> ghost, TransformComponent ghostTransformComponent, TimeSpan currentTime)
    {
        var targetUid = ghost.Comp.Target;

        if (TerminatingOrDeleted(targetUid) ||
            !_lagCompensationQuery.TryComp(targetUid, out var targetLagCompensationComponent) ||
            !_xformQuery.TryComp(targetUid, out var targetTransformComponent))
        {
            RemoveGhost(ghost.Comp.Projectile, ghost);
            return;
        }

        var rewoundTime = currentTime - ghost.Comp.LagDuration;
        var rewoundCoordinates = GetCompensatedCoordinates((targetUid, targetLagCompensationComponent, targetTransformComponent), rewoundTime);
        var rewoundMapCoordinates = _transform.ToMapCoordinates(rewoundCoordinates);

        // Target hopped maps since the ghost was spawned - leave the ghost where it last validly was rather
        // than snapping it across maps into whatever entity happens to occupy those coordinates there.
        if (rewoundMapCoordinates.MapId != ghostTransformComponent.MapID)
            return;

        _transform.SetCoordinates(ghost.Owner, ghostTransformComponent, rewoundCoordinates);
    }

    /// <summary>
    /// Spawns a rewound ghost for every <see cref="LagCompensationComponent"/> entity near the projectile's
    /// whole flight path - not just its muzzle point - that could plausibly have been dodging this shot, and
    /// registers each with the projectile so it's cleaned up once the shot resolves.
    /// </summary>
    private void SpawnCompensationGhosts(
        EntityUid projectileUid,
        EntityUid shooterUid,
        MapCoordinates projectileOrigin,
        Vector2 projectileDirection,
        float projectileSpeed,
        float maxDodgeDistance,
        TimeSpan lagDuration)
    {
        // Ghosts never outlive GhostLifetime, so a candidate further down the trajectory than the projectile
        // could travel in that time isn't worth spawning one for - its ghost would time out before the
        // projectile could ever reach it.
        var maxTravelDistance = projectileSpeed * GhostLifetime;
        var halfWidth = maxDodgeDistance + MaxHitboxRadius;

        // A rectangle hugging the projectile's entire flight path rather than a circle around its muzzle -
        // a dodging target could plausibly be anywhere near the trajectory line, not only near where the gun
        // was fired from. Box2Rotated rotates its Box's corners *around* Origin, so the box itself has to be
        // built in world space starting at the muzzle, not at local (0,0) - otherwise the whole rectangle
        // rotates into empty space nowhere near the projectile. Straight down the trajectory (+X after
        // rotation) starts exactly at the muzzle, so nothing behind the shooter is ever included.
        var muzzlePosition = projectileOrigin.Position;
        var localBounds = new Box2(
            muzzlePosition.X,
            muzzlePosition.Y - halfWidth,
            muzzlePosition.X + maxTravelDistance,
            muzzlePosition.Y + halfWidth);
        var searchBounds = new Box2Rotated(localBounds, projectileDirection.ToAngle(), muzzlePosition);

        // Dynamic/Static cover every mob hitbox; Sundries (non-collidable bodies), Sensors (non-hard
        // fixtures), and Contained (recursing into container contents) are all irrelevant for a hard mob
        // hitbox and just add search cost. Approximate skips the tighter per-fixture polygon check in favour
        // of broadphase AABBs, which is fine here since every downstream check re-validates precisely anyway.
        const LookupFlags candidateFlags = LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate;

        var candidates = new HashSet<Entity<LagCompensationComponent>>();
        _lookup.GetEntitiesIntersecting(projectileOrigin.MapId, searchBounds, candidates, candidateFlags);

        var sentTime = _timing.CurTime - lagDuration;

        foreach (var candidate in candidates)
        {
            var targetUid = candidate.Owner;

            if (targetUid == shooterUid || targetUid == projectileUid)
                continue;

            if (!_xformQuery.TryComp(targetUid, out var targetTransformComponent) || targetTransformComponent.MapID != projectileOrigin.MapId)
                continue;

            if (!_fixturesQuery.TryComp(targetUid, out var targetFixturesComponent) ||
                FindHardFixture(targetFixturesComponent) is not { } targetFixture ||
                targetFixture.Shape is not PhysShapeCircle targetShape)
            {
                // Every mob hitbox in this game is a circle; skip anything unexpected rather than guess a shape.
                continue;
            }

            var rewoundCoordinates = GetCompensatedCoordinates((targetUid, candidate.Comp, targetTransformComponent), sentTime);
            var rewoundMapCoordinates = _transform.ToMapCoordinates(rewoundCoordinates);

            if (rewoundMapCoordinates.MapId != projectileOrigin.MapId)
                continue;

            SpawnGhost(projectileUid, targetUid, targetFixture, targetShape, rewoundCoordinates, lagDuration);
        }
    }

    /// <summary>
    /// The fastest any compensated mob on <paramref name="mapId"/>, other than the shooter, can currently move, and at
    /// least <see cref="MinCompensationSpeed"/>: the furthest a target can have got from where the shooter saw it, per
    /// second of lag. Bounds the search for targets, so a mob sped up past base sprint speed is still found.
    /// </summary>
    public float GetMaxCompensationSpeed(MapId mapId, EntityUid shooterUid)
    {
        RefreshMapSpeeds();

        if (!_mapSpeeds.TryGetValue(mapId, out var mapSpeeds))
            return MinCompensationSpeed;

        // The shooter is left out, so if it is the fastest, the next fastest counts
        var maxSpeed = mapSpeeds.FastestUid == shooterUid ? mapSpeeds.SecondSpeed : mapSpeeds.FastestSpeed;
        return MathF.Max(MinCompensationSpeed, maxSpeed);
    }

    /// <summary>
    ///     The two fastest compensated mobs on each map, found once per tick rather than once per projectile: a burst of
    ///         fire or a room full of shooters would otherwise go over every mob for every shot.
    /// </summary>
    private readonly Dictionary<MapId, MapSpeeds> _mapSpeeds = new();

    private GameTick _mapSpeedsTick = GameTick.Zero;

    private record struct MapSpeeds(EntityUid FastestUid, float FastestSpeed, float SecondSpeed);

    private void RefreshMapSpeeds()
    {
        if (_mapSpeedsTick == _timing.CurTick)
            return;

        _mapSpeedsTick = _timing.CurTick;
        _mapSpeeds.Clear();

        var enumerator = EntityQueryEnumerator<LagCompensationComponent, MovementSpeedModifierComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out _, out var speedModifierComponent, out var transformComponent))
        {
            var speed = MathF.Max(speedModifierComponent.CurrentSprintSpeed, speedModifierComponent.CurrentWalkSpeed);
            var mapSpeeds = _mapSpeeds.GetValueOrDefault(transformComponent.MapID);

            if (speed > mapSpeeds.FastestSpeed)
                mapSpeeds = new MapSpeeds(uid, speed, mapSpeeds.FastestSpeed);
            else if (speed > mapSpeeds.SecondSpeed)
                mapSpeeds.SecondSpeed = speed;

            _mapSpeeds[transformComponent.MapID] = mapSpeeds;
        }
    }

    /// <summary>
    /// Spawns an invisible physics proxy at <paramref name="coordinates"/> carrying a copy of
    /// <paramref name="targetShape"/>, and ties it to <paramref name="projectileUid"/>. Kept in sync with
    /// its real target every tick afterward by <see cref="UpdateGhostPosition"/> - this is just its initial
    /// position.
    /// </summary>
    private void SpawnGhost(EntityUid projectileUid, EntityUid targetUid, Fixture targetFixture, PhysShapeCircle targetShape, EntityCoordinates coordinates, TimeSpan lagDuration)
    {
        var ghostUid = Spawn(null, coordinates);

        var ghostTransformComponent = Transform(ghostUid);
        ghostTransformComponent.GridTraversal = false;

        // Never sent to anyone: a client has no use for it, there is one per mob near each round's path, moved every tick,
        //      and a modified client could read off them who is being compensated for whose lag.
        _visibilitySystem.AddLayer(ghostUid, (ushort)VisibilityFlags.KsServerOnly);

        var ghostPhysicsComponent = AddComp<PhysicsComponent>(ghostUid);
        var ghostFixturesComponent = EnsureComp<FixturesComponent>(ghostUid);

        // Not hard: a physical push-apart response is meaningless for a body that's deleted the instant it's
        // touched, and PredictedProjectileSystem's own OnStartCollide only processes hard fixtures - keeping
        // this soft means that generic handler leaves the ghost alone and OnGhostStartCollide is the only
        // thing that ever reacts to it.
        var ghostShape = new PhysShapeCircle(targetShape.Radius, targetShape.Position);
        _fixtures.TryCreateFixture(
            ghostUid,
            ghostShape,
            GhostFixtureId,
            hard: false,
            collisionLayer: targetFixture.CollisionLayer,
            collisionMask: targetFixture.CollisionMask,
            manager: ghostFixturesComponent,
            body: ghostPhysicsComponent);

        _physics.WakeBody(ghostUid, body: ghostPhysicsComponent);

        var ghostComponent = AddComp<LagCompensationGhostComponent>(ghostUid);
        ghostComponent.Projectile = projectileUid;
        ghostComponent.Target = targetUid;
        ghostComponent.LagDuration = lagDuration;

        var despawnComponent = EnsureComp<TimedDespawnComponent>(ghostUid);
        despawnComponent.Lifetime = GhostLifetime;

        var projectileComponent = EnsureComp<LagCompensatingProjectileComponent>(projectileUid);
        projectileComponent.Ghosts.Add(ghostUid);
        projectileComponent.IgnoredRealTargets.Add(targetUid);
    }

    /// <summary>
    /// Returns the coordinates an entity's <see cref="LagCompensationComponent"/> recorded closest to
    /// <paramref name="targetTime"/>, falling back to its current position if it has no history.
    /// </summary>
    public static EntityCoordinates GetCompensatedCoordinates(Entity<LagCompensationComponent, TransformComponent> entity, TimeSpan targetTime)
    {
        var (_, lagCompensationComponent, targetTransformComponent) = entity;

        if (lagCompensationComponent.Positions.Count == 0)
            return targetTransformComponent.Coordinates;

        var coordinates = targetTransformComponent.Coordinates;

        foreach (var (time, position, _) in lagCompensationComponent.Positions)
        {
            coordinates = position;

            if (time >= targetTime)
                break;
        }

        return coordinates;
    }

    private static Fixture? FindHardFixture(FixturesComponent fixturesComponent)
    {
        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (fixture.Hard)
                return fixture;
        }

        return null;
    }

    /// <summary>
    /// Ghosts only ever collide with the one projectile they were spawned for.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGhostPreventCollide(Entity<LagCompensationGhostComponent> ghost, ref PreventCollideEvent args)
    {
        if (args.Cancelled)
            return;

        if (args.OtherEntity != ghost.Comp.Projectile)
            args.Cancelled = true;
    }

    /// <summary>
    /// A projectile never collides with the real entity behind a ghost it's already carrying - the ghost
    /// is the one deciding whether that target gets hit.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectilePreventCollide(Entity<LagCompensatingProjectileComponent> projectile, ref PreventCollideEvent args)
    {
        if (args.Cancelled)
            return;

        if (projectile.Comp.IgnoredRealTargets.Contains(args.OtherEntity))
            args.Cancelled = true;
    }

    /// <summary>
    ///     A reflected round is no longer its shooter's: nobody saw the world late for it, so it hits what is there now, and
    ///         not the ghosts left on its way.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectileReflected(Entity<LagCompensatingProjectileComponent> projectile, ref KsProjectileReflectedEvent args)
    {
        RemComp(projectile.Owner, projectile.Comp);
    }

    [SubscribeLocalEvent]
    private void OnGetShotLag(Entity<LagCompensatingProjectileComponent> projectile, ref KsGetShotLagEvent args)
    {
        if (projectile.Comp.LagDuration > args.Lag)
            args.Lag = projectile.Comp.LagDuration;
    }

    /// <summary>
    /// The ghost caught the projectile: resolve this candidate (win or lose) and, if it wins, redirect
    /// the hit onto the real target.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGhostStartCollide(Entity<LagCompensationGhostComponent> ghost, ref StartCollideEvent args)
    {
        if (args.OtherEntity != ghost.Comp.Projectile || args.OtherFixtureId != SharedProjectileSystem.ProjectileFixture)
            return;

        // Already caught by looking ahead (OnProjectileRayCollision), this same step or before.
        if (_ksRayCollisionSystem.WasSwept(ghost.Comp.Projectile, ghost.Owner))
            return;

        ResolveGhost(ghost);
    }

    /// <summary>
    ///     The ghost was in the round's way: resolve this candidate, win or lose, and if it wins, hit the real target.
    /// </summary>
    private void ResolveGhost(Entity<LagCompensationGhostComponent> ghost)
    {
        var projectileUid = ghost.Comp.Projectile;
        var targetUid = ghost.Comp.Target;

        RemoveGhost(projectileUid, ghost);

        if (TerminatingOrDeleted(targetUid) || TerminatingOrDeleted(projectileUid) || !CanReallyCollide(projectileUid, targetUid))
            return;

        MoveFromGhostToTarget(projectileUid, ghost.Owner, targetUid);
        HitRealTarget(projectileUid, targetUid);
    }

    /// <summary>
    ///     Brings what embeds along to the real target, to where on it it touched the ghost: it stays where it is when it
    ///         hits, and the ghost trails the target by the lag, so it hung in the air beside whoever was running.
    /// </summary>
    private void MoveFromGhostToTarget(EntityUid projectileUid, EntityUid ghostUid, EntityUid targetUid)
    {
        if (!_embeddableQuery.HasComp(projectileUid))
            return;

        var ghostCoordinates = _transform.GetMapCoordinates(ghostUid);
        var targetCoordinates = _transform.GetMapCoordinates(targetUid);
        if (ghostCoordinates.MapId != targetCoordinates.MapId)
            return;

        _transform.SetWorldPosition(projectileUid,
            _transform.GetWorldPosition(projectileUid) + targetCoordinates.Position - ghostCoordinates.Position);
    }

    /// <summary>
    ///     Offers the round's look ahead the nearest of its ghosts on the way. The ray it casts finds only hard fixtures, and
    ///         a ghost's is soft (see <see cref="SpawnGhost"/>), so it never saw them: a round moves more than a tile a
    ///         tick, and physics alone finds a ghost only when a step happens to end inside it. It stepped clean over one
    ///         across a whole band of distances, and the real target behind the ghost is never collided with.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectileLookAhead(Entity<LagCompensatingProjectileComponent> projectile, ref KsRayCollisionLookAheadEvent args)
    {
        if (projectile.Comp.Ghosts.Count == 0 ||
            !_fixturesQuery.TryComp(projectile, out var projectileFixturesComponent) ||
            !projectileFixturesComponent.Fixtures.TryGetValue(SharedProjectileSystem.ProjectileFixture, out var projectileFixture))
            return;

        // As wide as physics' overlap: the ghost's circle, widened by the round's own half-width.
        var projectileHalfWidth = GetHalfWidth(projectileFixture.Shape);

        foreach (var ghostUid in projectile.Comp.Ghosts)
        {
            if (!_fixturesQuery.TryComp(ghostUid, out var ghostFixturesComponent) ||
                !ghostFixturesComponent.Fixtures.TryGetValue(GhostFixtureId, out var ghostFixture) ||
                ghostFixture.Shape is not PhysShapeCircle ghostShape ||
                ((ghostFixture.CollisionLayer & projectileFixture.CollisionMask) == 0 &&
                 (ghostFixture.CollisionMask & projectileFixture.CollisionLayer) == 0) ||
                !_xformQuery.TryComp(ghostUid, out var ghostTransformComponent) ||
                ghostTransformComponent.MapID != args.MapId ||
                _ksRayCollisionSystem.WasSwept(projectile.Owner, ghostUid))
            {
                continue;
            }

            // One whose real target the round would not collide with is no collision: offered, it would use up one of the
            //      hits a step allows, and move the round on to its edge, for something it never touched.
            if (!_ghostQuery.TryComp(ghostUid, out var ghostComponent) ||
                TerminatingOrDeleted(ghostComponent.Target))
            {
                continue;
            }

            // As when it is resolved: with the real target no longer ignored for the ghost standing in for it.
            projectile.Comp.IgnoredRealTargets.Remove(ghostComponent.Target);
            var wouldCollide = CanReallyCollide(projectile.Owner, ghostComponent.Target);
            projectile.Comp.IgnoredRealTargets.Add(ghostComponent.Target);
            if (!wouldCollide)
                continue;

            var (ghostPosition, ghostRotation) = _transform.GetWorldPositionRotation(ghostTransformComponent);
            var centre = ghostPosition + ghostRotation.RotateVec(ghostShape.Position);
            if (TryGetCircleEntry(args.Origin, args.Step, centre, ghostShape.Radius + projectileHalfWidth, out var fraction))
                args.Offer(ghostUid, fraction);
        }
    }

    /// <summary>
    ///     Looking ahead, the round reached one of its ghosts: what <see cref="OnGhostStartCollide"/> does for physics' contact.
    ///         The round's own hit on the ghost (<see cref="PredictedProjectileSystem"/>) does nothing, as the ghost has no
    ///         hard fixture.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectileRayCollision(Entity<LagCompensatingProjectileComponent> projectile, ref KsRayCollisionEvent args)
    {
        if (!_ghostQuery.TryComp(args.OtherUid, out var ghostComponent) || ghostComponent.Projectile != projectile.Owner)
            return;

        ResolveGhost((args.OtherUid, ghostComponent));
    }

    /// <summary>
    ///     How far across <paramref name="shape"/> reaches from its middle, at least: a circle's radius, or half the shorter
    ///         side of anything else's bounds, so a ghost is never reached sooner than physics would reach it.
    /// </summary>
    private static float GetHalfWidth(IPhysShape shape)
    {
        if (shape is PhysShapeCircle circle)
            return circle.Radius;

        var bounds = shape.ComputeAABB(new Robust.Shared.Physics.Transform(Vector2.Zero, 0f), 0);
        return MathF.Min(bounds.Width, bounds.Height) * 0.5f;
    }

    /// <summary>
    ///     Where along <paramref name="step"/> from <paramref name="origin"/> a point first comes within
    ///         <paramref name="radius"/> of <paramref name="centre"/>: 0 if it already is.
    /// </summary>
    private static bool TryGetCircleEntry(Vector2 origin, Vector2 step, Vector2 centre, float radius, out float fraction)
    {
        fraction = 0f;
        var offset = origin - centre;
        var c = Vector2.Dot(offset, offset) - radius * radius;
        if (c <= 0f)
            return true;

        var a = Vector2.Dot(step, step);
        if (a <= float.Epsilon)
            return false;

        var b = 2f * Vector2.Dot(offset, step);
        var discriminant = b * b - 4f * a * c;
        if (discriminant < 0f)
            return false;

        fraction = (-b - MathF.Sqrt(discriminant)) / (2f * a);
        return fraction >= 0f && fraction <= 1f;
    }

    /// <summary>
    /// Does what physics would have done had the projectile touched the real target rather than its ghost.
    /// The ghost's fixture is soft, so the ghost/projectile contact itself is ignored by every hard-fixture
    /// collide handler - including <see cref="TriggerOnCollideComponent"/>, which is what detonates rockets.
    /// Calling only <see cref="PredictedProjectileSystem.DoHit"/> here dealt the impact damage and silently
    /// skipped the explosion; the trigger goes first, the same order <see cref="TriggerSystem"/>'s
    /// <c>before:</c> gives it on a real collision.
    /// </summary>
    private void HitRealTarget(EntityUid projectileUid, EntityUid targetUid)
    {
        if (_fixturesQuery.TryComp(targetUid, out var targetFixturesComponent) &&
            FindHardFixture(targetFixturesComponent) is { } targetFixture)
        {
            _triggerSystem.TryCollideTrigger(projectileUid, targetUid, SharedProjectileSystem.ProjectileFixture, targetFixture);
        }

        _projectile.DoHit(projectileUid, targetUid);
    }

    /// <summary>
    /// The shot resolved - whether against a ghost or a real, un-ghosted target - so every remaining
    /// ghost from this shot is stale.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectileHit(Entity<LagCompensatingProjectileComponent> projectile, ref ProjectileHitEvent args)
    {
        CleanupGhosts(projectile);
    }

    /// <summary>
    /// The shot is gone, or no longer lag-compensated: its ghosts stand in for nothing.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnProjectileShutdown(Entity<LagCompensatingProjectileComponent> projectile, ref ComponentShutdown args)
    {
        CleanupGhosts(projectile);
    }

    /// <summary>
    /// The ghost is gone with its candidate unresolved (it despawned, or was deleted): the real target is hit as
    /// itself again, or the round would go through it. <see cref="RemoveGhost"/> and <see cref="CleanupGhosts"/>
    /// take the ghost off the projectile first, so there is nothing left to do for theirs.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGhostShutdown(Entity<LagCompensationGhostComponent> ghost, ref ComponentShutdown args)
    {
        if (TryComp<LagCompensatingProjectileComponent>(ghost.Comp.Projectile, out var projectileComponent) &&
            projectileComponent.Ghosts.Remove(ghost.Owner))
        {
            projectileComponent.IgnoredRealTargets.Remove(ghost.Comp.Target);
        }
    }

    /// <summary>
    /// Re-raises the same <see cref="PreventCollideEvent"/> the physics engine would for a direct
    /// projectile/target collision, since the ghost stood in for the target instead. Lets faction/dodge/
    /// require-target/etc. rules still apply to the redirected hit.
    /// </summary>
    private bool CanReallyCollide(EntityUid projectileUid, EntityUid targetUid)
    {
        if (!_physicsQuery.TryComp(projectileUid, out var projectilePhysicsComponent) ||
            !_fixturesQuery.TryComp(projectileUid, out var projectileFixturesComponent) ||
            !projectileFixturesComponent.Fixtures.TryGetValue(SharedProjectileSystem.ProjectileFixture, out var projectileFixture) ||
            !_physicsQuery.TryComp(targetUid, out var targetPhysicsComponent) ||
            !_fixturesQuery.TryComp(targetUid, out var targetFixturesComponent) ||
            FindHardFixture(targetFixturesComponent) is not { } targetFixture)
        {
            return false;
        }

        var preventCollideEvent = new PreventCollideEvent(projectileUid, targetUid, projectilePhysicsComponent, targetPhysicsComponent, projectileFixture, targetFixture);
        RaiseLocalEvent(projectileUid, ref preventCollideEvent);
        if (preventCollideEvent.Cancelled)
            return false;

        preventCollideEvent = new PreventCollideEvent(targetUid, projectileUid, targetPhysicsComponent, projectilePhysicsComponent, targetFixture, projectileFixture);
        RaiseLocalEvent(targetUid, ref preventCollideEvent);
        return !preventCollideEvent.Cancelled;
    }

    private void RemoveGhost(EntityUid projectileUid, Entity<LagCompensationGhostComponent> ghost)
    {
        if (TryComp<LagCompensatingProjectileComponent>(projectileUid, out var projectileComponent))
        {
            projectileComponent.Ghosts.Remove(ghost.Owner);
            projectileComponent.IgnoredRealTargets.Remove(ghost.Comp.Target);
        }

        QueueDel(ghost.Owner);
    }

    private void CleanupGhosts(Entity<LagCompensatingProjectileComponent> projectile)
    {
        foreach (var ghostUid in projectile.Comp.Ghosts)
        {
            QueueDel(ghostUid);
        }

        projectile.Comp.Ghosts.Clear();
        projectile.Comp.IgnoredRealTargets.Clear();
    }
}
