using System.Numerics;
using Content.Server._KS14.NPC.TargetShape;
using Content.Server._KS14.WeldedParts;
using Content.Shared._KS14.Projectiles;
using Content.Server.Interaction;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.LineOfFire;

/// <summary>
///     Where the rounds from a gun's next trigger pull can go: see <see cref="NpcLineOfFireSystem.GetShotCone"/>.
/// </summary>
/// <param name="Spread">The whole cone they land in: the gun's own spread, plus a pellet spread.</param>
/// <param name="Projectiles">How many projectiles each round throws into it: more than one for buckshot.</param>
/// <param name="Speed">How fast they fly, in tiles a second. Infinite for a beam.</param>
/// <param name="HalfWidth">How far either side of its line a round hits things, in tiles.</param>
/// <param name="BackReach">How far behind where it is spawned, the shooter's middle, a round reaches, in tiles.</param>
/// <param name="Rounds">How many rounds the trigger pull fires: the rest of a burst, or one.</param>
/// <param name="RoundInterval">The time between those rounds, in seconds.</param>
public readonly record struct NpcShotCone(Angle Spread, int Projectiles, float Speed, float HalfWidth, float BackReach, int Rounds, float RoundInterval)
{
    /// <summary>
    ///     How far to either side of the aim a round may go, in radians.
    /// </summary>
    public float HalfAngle => (float) Math.Abs(Spread.Theta) / 2f;

    /// <summary>
    ///     How long from the first of <see cref="Rounds"/> to the last, in seconds.
    /// </summary>
    public float BurstTime => (Rounds - 1) * RoundInterval;
}

/// <summary>
///     Whether an NPC could hit something from somewhere, which is not the same as being able to see it. Sight goes by what
///         blocks light (see <see cref="Perception.NpcLineOfSightSystem"/>), and a shot goes by what that shot collides with:
///         glass stops a bullet and lets through a laser and some energy bolts, and a locker stops both and hides nothing.
///         Everything an NPC decides about shooting goes through here, so that it never waits on a shot it cannot take,
///         or walks round a window it could shoot through.
/// </summary>
public sealed partial class NpcLineOfFireSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private InteractionSystem _interactionSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private RayCastSystem _rayCastSystem = default!;
    [Dependency] private KsWeldedPartsSystem _weldedPartsSystem = default!;
    [Dependency] private Content.Shared._KS14.Planet.KsPlanetWrapSystem _planetWrapSystem = default!;
    [Dependency] private NpcTargetShapeSystem _npcTargetShapeSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<BallisticAmmoProviderComponent> _ballisticAmmoProviderQuery = default!;
    [Dependency] private EntityQuery<BasicEntityAmmoProviderComponent> _basicEntityAmmoProviderQuery = default!;
    [Dependency] private EntityQuery<BatteryAmmoProviderComponent> _batteryAmmoProviderQuery = default!;
    [Dependency] private EntityQuery<BroadphaseComponent> _broadphaseQuery = default!;
    [Dependency] private EntityQuery<CartridgeAmmoComponent> _cartridgeAmmoQuery = default!;
    [Dependency] private EntityQuery<Content.Shared._KS14.Planet.KsPlanetSeamProxyComponent> _seamProxyQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<RevolverAmmoProviderComponent> _revolverAmmoProviderQuery = default!;
    [Dependency] private EntityQuery<StandingStateComponent> _standingStateQuery = default!;

    /// <summary>
    ///     For a gun it can tell nothing about, and an NPC with no gun at all.
    /// </summary>
    private const CollisionGroup UnknownShotMask = SharedInteractionSystem.InRangeUnobstructedMask;

    private const int MaxRoundsToFollow = 4;

    /// <summary>
    ///     How near a shot's start the middle of what it hits must be for that to be the shooter: see
    ///         <see cref="TryGetFirstHit"/>. Squared, in tiles.
    /// </summary>
    private const float ShooterMiddleDistanceSquared = 0.0001f;

    /// <summary>
    ///     How far either side of its line a round hits things, for one whose fixture tells nothing: a bullet's.
    /// </summary>
    private const float DefaultHalfWidth = 0.1f;

    /// <summary>
    ///     How far behind its middle a round reaches, for one whose fixture tells nothing: a bullet's.
    /// </summary>
    private const float DefaultBackReach = 0.3f;

    /// <summary>
    ///     What a round fires, as far as a shot goes: what it collides with, whether it is a beam, how wide and long it is, and
    ///         the pellet spread, if it splits into several.
    /// </summary>
    private readonly record struct NpcShotInfo(CollisionGroup Mask, bool Hitscan, float HalfWidth, float BackReach, Angle? PelletSpread, int PelletCount);

    private static readonly NpcShotInfo UnknownShot = new(UnknownShotMask, false, DefaultHalfWidth, DefaultBackReach, null, 1);

    /// <summary>
    ///     What each round fires, by the round's prototype. Fixtures are not cheap to read off a prototype, and this is asked
    ///         for every few ticks per NPC, and on every shot.
    /// </summary>
    private readonly Dictionary<EntProtoId, NpcShotInfo> _shots = new();

    private SharedInteractionSystem.Ignored _isMob = default!;

    /// <summary>
    ///     For a sight check by collision mask that no mob ends, standing or not: every mob is on the
    ///         <see cref="CollisionGroup.Opaque"/> layer. Nor does a welded vehicle (a tank), Opaque for the same reason.
    ///         Made once, not on every cast.
    /// </summary>
    public SharedInteractionSystem.Ignored IsMob => _isMob;

    /// <summary>
    ///     <see cref="_isMob"/> as the ray query takes it: made once, not on every cast.
    /// </summary>
    private Func<EntityUid, bool> _isMobPredicate = default!;

    /// <summary>
    ///     For a sight check by collision mask, which a body on the floor must not end: whether this is a mob lying down or
    ///         dead. Every mob is on the <see cref="CollisionGroup.Opaque"/> layer, so lasers hit those standing, but one on
    ///         the floor hides nothing, and rounds and beams pass over it unless aimed at it
    ///         (<c>RequireProjectileTargetComponent</c>, active while it is down). Made once, not on every cast.
    /// </summary>
    public SharedInteractionSystem.Ignored IsLyingMob { get; private set; } = default!;

    /// <summary>
    ///     What <see cref="CanRoundReach(EntityUid, EntityUid)"/>'s ray passes through: any mob, the shooter and the target, and a welded vehicle
    ///         friendly to the shooter, whose rounds pass through it (<c>KsWeldedPartsSystem</c>). Made once, not on every
    ///         cast; the two it reads are set just before each.
    /// </summary>
    private Func<EntityUid, bool> _isIgnoredByRound = default!;

    private EntityUid _roundShooterUid;
    private EntityUid _roundTargetUid;

    /// <summary>
    ///     What <see cref="HasLineOfFire(EntityUid, EntityUid, float)"/>'s rays to a vehicle's sample points pass through: any
    ///         mob or welded vehicle (<see cref="IsMob"/>), the shooter, and the vehicle itself, whose hull every sample point
    ///         is inside. Made once; the two it reads are set just before each cast.
    /// </summary>
    private SharedInteractionSystem.Ignored _isMobShooterOrShapeTarget = default!;

    private EntityUid _shapeShooterUid;
    private EntityUid _shapeTargetUid;

    /// <summary>
    ///     What <see cref="InSight"/>'s rays to a vehicle's sample points pass through: the shooter, the vehicle itself, and
    ///         whatever its caller's predicate lets through (<see cref="_shapeSightIgnored"/>). Made once; the three it reads
    ///         are set just before each cast.
    /// </summary>
    private SharedInteractionSystem.Ignored _isShooterShapeTargetOrSightIgnored = default!;

    private SharedInteractionSystem.Ignored? _shapeSightIgnored;

    /// <summary>
    ///     Where a vehicle's sample points are written, reused: main thread only.
    /// </summary>
    private readonly Vector2[] _shapeSamplePoints = new Vector2[NpcTargetShapeSystem.MaxSamplePoints];

    /// <summary>
    ///     <see cref="CanRoundReach(EntityUid, EntityUid)"/>'s hit, if any. Reused, so that it stops allocating once it has held one.
    /// </summary>
    private RayResult _roundRayResult = new();

    /// <summary>
    ///     The stretches of a ray on the planet, when it crosses the edge of one that wraps. Main thread only.
    /// </summary>
    private readonly List<(Vector2 Start, Vector2 End)> _wrapPieces = new();

    public override void Initialize()
    {
        base.Initialize();

        // A friendly welded whole (a tank of its side) lets its rounds through: KsWeldedPartsSystem. A wrapping planet's
        //      seam stand-ins lie past its edges, which the ray's stretches only touch at their ends.
        _isIgnoredByRound = uid => uid == _roundShooterUid || uid == _roundTargetUid || _mobStateQuery.HasComp(uid) ||
            _weldedPartsSystem.IsFriendlyWhole(_roundShooterUid, uid) || _seamProxyQuery.HasComp(uid);

        // A welded vehicle hides no more than a mob does: it is Opaque, to be hit by lasers, as mobs are
        _isMob = uid => _mobStateQuery.HasComp(uid) || _weldedPartsSystem.TryGetWhole(uid, out _);
        _isMobShooterOrShapeTarget = uid => uid == _shapeShooterUid || uid == _shapeTargetUid || _isMob(uid);
        _isShooterShapeTargetOrSightIgnored = uid => uid == _shapeShooterUid || uid == _shapeTargetUid ||
            _shapeSightIgnored is { } ignored && ignored(uid);
        _isMobPredicate = uid => _mobStateQuery.HasComp(uid);
        IsLyingMob = uid => _mobStateQuery.TryComp(uid, out var mobState) &&
            (mobState.CurrentState == MobState.Dead ||
                (_standingStateQuery.TryComp(uid, out var standingState) && !standingState.Standing));

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(_ => _shots.Clear());
    }

    /// <summary>
    ///     What the next shot from what <paramref name="shooterUid"/> is holding would collide with.
    /// </summary>
    public CollisionGroup GetShotMask(EntityUid shooterUid)
    {
        return TryGetNextShot(shooterUid, out var shot) ? shot.Mask : UnknownShotMask;
    }

    /// <summary>
    ///     What the next round from what <paramref name="shooterUid"/> is holding would collide with, if it can tell: what
    ///         walls, windows and the like stop it. A laser goes through glass; a bullet does not.
    /// </summary>
    public bool TryGetShotMask(EntityUid shooterUid, out CollisionGroup mask)
    {
        mask = default;
        if (!TryGetNextShot(shooterUid, out var shot))
            return false;

        mask = shot.Mask;
        return true;
    }

    /// <summary>
    ///     Whether the next shot from what <paramref name="shooterUid"/> is holding is hitscan: a beam, not a projectile. Only a
    ///         projectile passes through those its shooter would rather not hit (<c>KsFactionCollisionShooter</c>).
    /// </summary>
    public bool FiresHitscan(EntityUid shooterUid)
    {
        return TryGetNextShot(shooterUid, out var shot) && shot.Hitscan;
    }

    private bool TryGetNextShot(EntityUid shooterUid, out NpcShotInfo shot)
    {
        shot = default;
        return _gunSystem.TryGetGun(shooterUid, out var gunEntity) && TryGetGunShot(gunEntity.Owner, out shot);
    }

    private bool TryGetGunShot(EntityUid gunUid, out NpcShotInfo shot)
    {
        shot = default;

        if (!TryGetNextAmmo(gunUid, out var ammoUid, out var ammoPrototype))
            return false;

        if (ammoUid is { } uid)
        {
            if (_cartridgeAmmoQuery.TryComp(uid, out var cartridgeComponent))
                ammoPrototype = cartridgeComponent.Prototype;
            else if (MetaData(uid).EntityPrototype is { } entityPrototype)
                ammoPrototype = entityPrototype.ID;
        }

        if (ammoPrototype is not { } prototypeId)
            return false;

        if (!_shots.TryGetValue(prototypeId, out shot))
        {
            shot = GetShot(prototypeId);
            _shots[prototypeId] = shot;
        }

        return true;
    }

    /// <summary>
    ///     Where the rounds of <paramref name="gun"/>'s next trigger pull can go. The gun's spread is what
    ///         <c>SharedGunSystem.GetRecoilAngle</c> will make of it, round by round, at the widest it gets over the rest of a
    ///         burst; or, with <paramref name="worstCase"/>, the widest it ever gets. A pellet spread, if the round splits,
    ///         goes on top, narrowed as it is when fired (a choke). With no ammo to look at: the gun's spread, one bullet.
    /// </summary>
    public NpcShotCone GetShotCone(Entity<GunComponent> gun, bool worstCase = false)
    {
        if (!TryGetGunShot(gun.Owner, out var shot))
            shot = UnknownShot;

        var burst = gun.Comp.SelectedMode == SelectiveFire.Burst;
        var rounds = burst
            ? Math.Max(1, gun.Comp.ShotsPerBurstModified - (gun.Comp.BurstActivated ? gun.Comp.BurstShotsCount : 0))
            : 1;
        var roundInterval = burst && gun.Comp.BurstFireRate > 0f ? 1f / gun.Comp.BurstFireRate : 0f;

        var gunSpread = worstCase ? gun.Comp.MaxAngleModified : GetPredictedSpread(gun.Comp, rounds, roundInterval);

        var pelletSpread = Angle.Zero;
        var projectiles = 1;

        if (shot.PelletSpread is { } spread)
        {
            var spreadEvent = new GunGetAmmoSpreadEvent(spread);
            RaiseLocalEvent(gun.Owner, ref spreadEvent);
            pelletSpread = spreadEvent.Spread;
            projectiles = Math.Max(shot.PelletCount, 1);
        }

        return new NpcShotCone(gunSpread + pelletSpread,
            projectiles,
            shot.Hitscan ? float.PositiveInfinity : gun.Comp.ProjectileSpeedModified,
            shot.Hitscan ? 0f : shot.HalfWidth,
            shot.Hitscan ? 0f : shot.BackReach,
            rounds,
            roundInterval);
    }

    /// <summary>
    ///     The widest the gun's spread gets over its next <paramref name="rounds"/> rounds: <c>GetRecoilAngle</c>'s working,
    ///         which widens it by each round and lets it settle back between them, without its side effects.
    /// </summary>
    private Angle GetPredictedSpread(GunComponent gunComponent, int rounds, float roundInterval)
    {
        var now = _gameTiming.CurTime;
        var nextFire = gunComponent.NextFire > now ? gunComponent.NextFire : now;
        var settle = Math.Max(0.0, (nextFire - gunComponent.LastFire).TotalSeconds);
        var theta = gunComponent.CurrentAngle.Theta;
        var widest = 0.0;

        for (var round = 0; round < rounds; round++)
        {
            theta = Math.Clamp(theta + gunComponent.AngleIncreaseModified.Theta - gunComponent.AngleDecayModified.Theta * settle,
                gunComponent.MinAngleModified.Theta,
                gunComponent.MaxAngleModified.Theta);
            widest = Math.Max(widest, theta);
            settle = roundInterval;
        }

        return new Angle(widest);
    }

    /// <summary>
    ///     Whether <paramref name="shooterUid"/> could hit <paramref name="targetUid"/> from where it stands. A vehicle is hit
    ///         anywhere on its hull: in range by its nearest part, and in line of fire if any of its sample points is
    ///         (<see cref="NpcTargetShapeSystem"/>), not only its middle.
    /// </summary>
    public bool HasLineOfFire(EntityUid shooterUid, EntityUid targetUid, float range)
    {
        if (!_npcTargetShapeSystem.HasShape(targetUid))
            return _interactionSystem.InRangeUnobstructed(shooterUid, targetUid, range, GetShotMask(shooterUid), _isMob);

        var from = _transformSystem.GetMapCoordinates(shooterUid);
        if (from.MapId != Transform(targetUid).MapID || from.MapId == MapId.Nullspace)
            return false;

        if (range > 0f && GetHullDistance(targetUid, from) > range)
            return false;

        return AnySamplePointClear(shooterUid, targetUid, from, GetShotMask(shooterUid), _isMobShooterOrShapeTarget);
    }

    /// <summary>
    ///     Whether <paramref name="shooterUid"/> sees <paramref name="targetUid"/>, within <paramref name="range"/>, by what
    ///         blocks light (<see cref="CollisionGroup.Opaque"/>), passing through whatever <paramref name="ignored"/> lets
    ///         through: <see cref="IsMob"/> or <see cref="IsLyingMob"/>. A vehicle is seen by any part of its hull, as perception
    ///         sees it (<see cref="NpcTargetShapeSystem"/>): in range by its nearest part, and in sight if any of its sample
    ///         points is. Anything else is <c>InRangeUnobstructed</c> to it, as a turret's sight check always was.
    /// </summary>
    public bool InSight(EntityUid shooterUid, EntityUid targetUid, float range, SharedInteractionSystem.Ignored ignored)
    {
        if (!_npcTargetShapeSystem.HasShape(targetUid))
            return _interactionSystem.InRangeUnobstructed(shooterUid, targetUid, range, CollisionGroup.Opaque, predicate: ignored);

        var from = _transformSystem.GetMapCoordinates(shooterUid);
        if (from.MapId != Transform(targetUid).MapID || from.MapId == MapId.Nullspace)
            return false;

        if (range > 0f && GetHullDistance(targetUid, from) > range)
            return false;

        _shapeSightIgnored = ignored;
        var clear = AnySamplePointClear(shooterUid, targetUid, from, CollisionGroup.Opaque, _isShooterShapeTargetOrSightIgnored);
        _shapeSightIgnored = null;
        return clear;
    }

    /// <summary>
    ///     How far <paramref name="from"/> is from the nearest part of <paramref name="targetUid"/>'s hull, on the same map, across
    ///         an edge of a wrapping planet if that is nearer.
    /// </summary>
    private float GetHullDistance(EntityUid targetUid, MapCoordinates from)
    {
        var target = _transformSystem.GetMapCoordinates(targetUid);
        var shift = _planetWrapSystem.NearestImage(from, target).Position - target.Position;
        return _npcTargetShapeSystem.GetDistance(targetUid, from.Position - shift);
    }

    /// <summary>
    ///     Whether a ray by <paramref name="mask"/> from <paramref name="from"/> gets to any of <paramref name="targetUid"/>'s
    ///         sample points, passing through what <paramref name="ignored"/> lets through, which may read
    ///         <see cref="_shapeShooterUid"/> and <see cref="_shapeTargetUid"/>.
    /// </summary>
    private bool AnySamplePointClear(EntityUid shooterUid,
        EntityUid targetUid,
        MapCoordinates from,
        CollisionGroup mask,
        SharedInteractionSystem.Ignored ignored)
    {
        _shapeShooterUid = shooterUid;
        _shapeTargetUid = targetUid;
        var count = _npcTargetShapeSystem.GetSamplePoints(targetUid, _shapeSamplePoints);
        var clear = false;
        for (var i = 0; i < count && !clear; i++)
        {
            clear = _interactionSystem.InRangeUnobstructed(from, new MapCoordinates(_shapeSamplePoints[i], from.MapId), -1f, mask,
                ignored);
        }

        _shapeShooterUid = EntityUid.Invalid;
        _shapeTargetUid = EntityUid.Invalid;
        return clear;
    }

    /// <inheritdoc cref="HasLineOfFire(EntityUid, EntityUid, float)"/>
    /// <remarks>
    ///     What is shot at can be solid and no mob, a turret say, and is not in the way of a shot at itself: what
    ///         <paramref name="coordinates"/> are on, and <paramref name="targetUid"/> where they are of a spot it is at.
    /// </remarks>
    public bool HasLineOfFire(EntityUid shooterUid, EntityCoordinates coordinates, float range, EntityUid? targetUid = null)
    {
        var onUid = coordinates.EntityId;
        return _interactionSystem.InRangeUnobstructed(shooterUid,
            coordinates,
            range,
            GetShotMask(shooterUid),
            uid => uid == onUid || uid == targetUid || _isMob(uid));
    }

    /// <summary>
    ///     Whether the next round from what <paramref name="shooterUid"/> is holding would get from it to
    ///         <paramref name="targetUid"/>, by what that round collides with: glass stops a bullet and not a laser. Mobs do not
    ///         count (one may be gone by then; friends in the way are for <c>NpcSquadFireLaneSystem</c>), nor do the shooter's
    ///         own body or the target's. One ray from middle to middle, with no allocation once warm: for asking of every
    ///         candidate target while planning, and every few ticks in a fight. A turret's hold fire
    ///         (<c>NPCRangedCombatComponent.KsTargetInLineOfFire</c>) and its choice of target
    ///         (<c>KsTargetInLineOfFireCon</c>) both ask this, so the two never disagree.
    /// </summary>
    /// <remarks>
    ///     Main thread only: the ray's state is kept on the system. NPC systems and planning never run anywhere else.
    /// </remarks>
    public bool CanRoundReach(EntityUid shooterUid, EntityUid targetUid)
    {
        if (!_npcTargetShapeSystem.HasShape(targetUid))
            return CanRoundReach(shooterUid, targetUid, _transformSystem.GetMapCoordinates(targetUid));

        return TryGetReachablePoint(shooterUid, targetUid, out _);
    }

    /// <summary>
    ///     Where on <paramref name="targetUid"/> a round from <paramref name="shooterUid"/> would get to
    ///         (<see cref="CanRoundReach(EntityUid, EntityUid)"/>), in world space: its middle if it can, else, for a vehicle,
    ///         the first of its hull's sample points that it can (<see cref="NpcTargetShapeSystem.GetSamplePoints"/>). False if
    ///         none: up to <see cref="NpcTargetShapeSystem.MaxSamplePoints"/> rays, for a vehicle.
    /// </summary>
    public bool TryGetReachablePoint(EntityUid shooterUid, EntityUid targetUid, out Vector2 point)
    {
        var mapId = Transform(targetUid).MapID;
        var count = _npcTargetShapeSystem.GetSamplePoints(targetUid, _shapeSamplePoints);
        for (var i = 0; i < count; i++)
        {
            point = _shapeSamplePoints[i];
            if (CanRoundReach(shooterUid, targetUid, new MapCoordinates(point, mapId)))
                return true;
        }

        point = default;
        return false;
    }

    /// <summary>
    ///     <see cref="CanRoundReach(EntityUid, EntityUid)"/> to one point, <paramref name="to"/>, on
    ///         <paramref name="targetUid"/>.
    /// </summary>
    private bool CanRoundReach(EntityUid shooterUid, EntityUid targetUid, MapCoordinates to)
    {
        var from = _transformSystem.GetMapCoordinates(shooterUid);
        if (from.MapId != to.MapId || from.MapId == MapId.Nullspace)
            return false;

        // Across a wrapping planet's seam, if that is the short way.
        to = _planetWrapSystem.NearestImage(from, to);
        var translation = to.Position - from.Position;
        if (translation.LengthSquared() < 0.0001f)
            return true;

        if (!_mapSystem.TryGetMap(from.MapId, out var mapUid))
            return false;

        _roundShooterUid = shooterUid;
        _roundTargetUid = targetUid;
        _roundRayResult.Results.Clear();

        var filter = new QueryFilter
        {
            MaskBits = (int) GetShotMask(shooterUid),
            IsIgnored = _isIgnoredByRound,
        };

        // Each stretch on the planet where it really lies, when the ray crosses the edge of one that wraps.
        _planetWrapSystem.SplitAcross(from.MapId, from.Position, to.Position, _wrapPieces);

        foreach (var (start, end) in _wrapPieces)
        {
            if ((end - start).LengthSquared() <= 0f)
                continue;

            var state = new RoundRayState(this, start, end - start, filter);

            if (_broadphaseQuery.TryComp(mapUid.Value, out var mapBroadphaseComponent))
                CastRoundRay((mapUid.Value, mapBroadphaseComponent), ref state);

            if (!_roundRayResult.Hit)
            {
                var bounds = new Box2(Vector2.Min(start, end), Vector2.Max(start, end));
                _mapSystem.FindGridsIntersecting(mapUid.Value,
                    bounds,
                    ref state,
                    static (EntityUid gridUid, MapGridComponent _, ref RoundRayState rayState) =>
                    {
                        var system = rayState.System;
                        if (system._broadphaseQuery.TryComp(gridUid, out var broadphaseComponent))
                            system.CastRoundRay((gridUid, broadphaseComponent), ref rayState);

                        return !system._roundRayResult.Hit;
                    },
                    approx: true,
                    includeMap: false);
            }

            if (_roundRayResult.Hit)
                break;
        }

        _roundShooterUid = EntityUid.Invalid;
        _roundTargetUid = EntityUid.Invalid;
        return !_roundRayResult.Hit;
    }

    /// <summary>
    ///     <see cref="CanRoundReach(EntityUid, EntityUid)"/>'s ray against one broadphase, the map's or a grid's, in that broadphase's frame, as
    ///         <c>RayCastSystem.CastRayClosest(MapId, ...)</c> does it, but into a result kept between calls.
    /// </summary>
    private void CastRoundRay(Entity<BroadphaseComponent> broadphase, ref RoundRayState state)
    {
        var transform = _physicsSystem.GetPhysicsTransform(broadphase.Owner);
        var localOrigin = Robust.Shared.Physics.Transform.InvTransformPoint(transform, state.Origin);
        var localTranslation = Robust.Shared.Physics.Transform.InvTransformPoint(transform, state.Origin + state.Translation) - localOrigin;
        _rayCastSystem.CastRayClosest((broadphase.Owner, broadphase.Comp), ref _roundRayResult, localOrigin, localTranslation, state.Filter);
    }

    private readonly struct RoundRayState(NpcLineOfFireSystem system, Vector2 origin, Vector2 translation, QueryFilter filter)
    {
        public readonly NpcLineOfFireSystem System = system;
        public readonly Vector2 Origin = origin;
        public readonly Vector2 Translation = translation;
        public readonly QueryFilter Filter = filter;
    }

    /// <summary>
    ///     Whether a shot colliding with <paramref name="shotMask"/> would get from one place to the other. Mobs do not count:
    ///         one may be gone by then. Friends in the way are for <c>NpcSquadFireLaneSystem.IsFriendInLineOfFire</c>, when the
    ///         shot is fired: whether they are hit depends on the shot (<c>KsFactionCollisionShooter</c>, hitscan).
    /// </summary>
    public bool IsClear(MapCoordinates from, MapCoordinates to, CollisionGroup shotMask)
    {
        return _interactionSystem.InRangeUnobstructed(from, to, -1f, shotMask, _isMob);
    }

    /// <summary>
    ///     As <see cref="IsClear(MapCoordinates, MapCoordinates, CollisionGroup)"/>, to where <paramref name="targetUid"/> is.
    ///         What is there can be solid itself, a turret say, and does not count as in the way of a shot at it.
    /// </summary>
    public bool IsClear(MapCoordinates from, MapCoordinates to, CollisionGroup shotMask, EntityUid targetUid)
    {
        return _interactionSystem.InRangeUnobstructed(from, to, -1f, shotMask, uid => uid == targetUid || _isMob(uid));
    }

    /// <summary>
    ///     How far either side of its line a thrown grenade hits things, in tiles: the radius of a hand grenade's fixture
    ///         (<c>GrenadeBase</c>). Asked before there is a grenade to look at, while choosing what to throw at.
    /// </summary>
    public const float GrenadeRadius = 0.2f;

    /// <summary>
    ///     Whether something thrown from one place would get to the other: <see cref="IsClear"/> for what a thrown item
    ///         collides with, along the line and along either side of it, <paramref name="radius"/> out, as a grenade is not a
    ///         point. Glass can be seen through and stops a throw; a doorway taken at a slant clips its frame.
    /// </summary>
    public bool IsThrowClear(MapCoordinates from, MapCoordinates to, float radius = GrenadeRadius)
    {
        // Across a wrapping planet's seam, if that is the short way, so that the sides run along that way.
        to = _planetWrapSystem.NearestImage(from, to);

        if (!IsClear(from, to, CollisionGroup.ItemMask))
            return false;

        var offset = to.Position - from.Position;
        var length = offset.Length();
        if (radius <= 0f || length < 0.01f)
            return true;

        var side = new Vector2(-offset.Y, offset.X) * (radius / length);
        return IsClear(from.Offset(side), to.Offset(side), CollisionGroup.ItemMask) &&
            IsClear(from.Offset(-side), to.Offset(-side), CollisionGroup.ItemMask);
    }

    /// <summary>
    ///     How far along the way to <paramref name="to"/> a shot from <paramref name="shooterUid"/> would get.
    /// </summary>
    public float GetClearDistance(EntityUid shooterUid, MapCoordinates from, MapCoordinates to)
    {
        to = _planetWrapSystem.NearestImage(from, to);
        return TryGetFirstHit(from, to, GetShotMask(shooterUid), out var hit) ? hit.Distance : (to.Position - from.Position).Length();
    }

    /// <summary>
    ///     What a shot colliding with <paramref name="shotMask"/> would hit first on its way from one place to the other, if
    ///         anything. Mobs do not count: see <see cref="IsClear"/>. Nor does whatever has its middle where the shot starts:
    ///         the shooter itself, a turret's own body, which its rounds leave and never hit, and which would otherwise hide
    ///         everything from it.
    /// </summary>
    public bool TryGetFirstHit(MapCoordinates from, MapCoordinates to, CollisionGroup shotMask, out RayCastResults hit)
    {
        hit = default;

        // Across a wrapping planet's seam, if that is the short way, each stretch on the planet where it really lies:
        //      past the edge stand only the stand-ins for what is solid just across it, which no stretch reaches.
        to = _planetWrapSystem.NearestImage(from, to);
        var direction = to.Position - from.Position;
        if (from.MapId != to.MapId || direction.LengthSquared() < 0.0001f)
            return false;

        _planetWrapSystem.SplitAcross(from.MapId, from.Position, to.Position, _wrapPieces);
        var travelled = 0f;

        foreach (var (start, end) in _wrapPieces)
        {
            var distance = (end - start).Length();
            if (distance <= 0f)
                continue;

            var ray = new CollisionRay(start, (end - start) / distance, (int) shotMask);
            var nearest = float.MaxValue;

            // Every hit, not the first: the first is the first the broadphase came across, not the nearest.
            foreach (var result in _physicsSystem.IntersectRayWithPredicate(from.MapId, ray, distance, _isMobPredicate, returnOnFirstHit: false))
            {
                if (result.Distance >= nearest ||
                    _seamProxyQuery.HasComp(result.HitEntity) ||
                    Vector2.DistanceSquared(_transformSystem.GetWorldPosition(result.HitEntity), from.Position) < ShooterMiddleDistanceSquared)
                    continue;

                nearest = result.Distance;
                hit = new RayCastResults(travelled + result.Distance, result.HitPos, result.HitEntity);
            }

            if (nearest < float.MaxValue)
                return true;

            travelled += distance;
        }

        return false;
    }

    /// <summary>
    ///     The round <paramref name="gunUid"/> will fire next, either as a spawned entity or, where it has not been
    ///         spawned yet, as a prototype. Covers the common providers; others report nothing.
    /// </summary>
    public bool TryGetNextAmmo(EntityUid gunUid, out EntityUid? ammoUid, out EntProtoId? ammoPrototype)
    {
        ammoUid = null;
        ammoPrototype = null;

        // Anything chambered goes first.
        if (_gunSystem.GetChamberEntity(gunUid) is { } chamberedUid)
        {
            ammoUid = chamberedUid;
            return true;
        }

        if (_batteryAmmoProviderQuery.TryComp(gunUid, out var batteryComponent))
        {
            ammoPrototype = batteryComponent.Prototype;
            return true;
        }

        if (_basicEntityAmmoProviderQuery.TryComp(gunUid, out var basicEntityComponent))
        {
            ammoPrototype = basicEntityComponent.Proto;
            return true;
        }

        if (_revolverAmmoProviderQuery.TryComp(gunUid, out var revolverComponent) &&
            revolverComponent.CurrentIndex < revolverComponent.Chambers.Length)
        {
            if (revolverComponent.CurrentIndex < revolverComponent.AmmoSlots.Count &&
                revolverComponent.AmmoSlots[revolverComponent.CurrentIndex] is { } slotUid)
                ammoUid = slotUid;
            else if (revolverComponent.Chambers[revolverComponent.CurrentIndex] == true)
                ammoPrototype = revolverComponent.FillPrototype;

            return ammoUid != null || ammoPrototype != null;
        }

        // A detachable magazine, or ammo held by the gun itself (a pump shotgun's tube).
        var providerUid = _containerSystem.TryGetContainer(gunUid, SharedGunSystem.MagazineSlot, out var container) &&
            container is ContainerSlot { ContainedEntity: { } magazineUid }
                ? magazineUid
                : gunUid;

        if (!_ballisticAmmoProviderQuery.TryComp(providerUid, out var ballisticComponent))
            return false;

        // Spawned rounds are fired from the end of the list before any unspawned ones are made.
        if (ballisticComponent.Entities.Count > 0)
            ammoUid = ballisticComponent.Entities[^1];
        else if (ballisticComponent.UnspawnedCount > 0)
            ammoPrototype = ballisticComponent.Proto;

        return ammoUid != null || ammoPrototype != null;
    }

    /// <summary>
    ///     Looks through a round to what it actually fires: a beam, or a projectile, maybe by way of a cartridge or a spread.
    ///         A projectile that spreads (buckshot) is itself the first of the pellets.
    /// </summary>
    private NpcShotInfo GetShot(EntProtoId prototypeId)
    {
        Angle? pelletSpread = null;
        var pelletCount = 1;

        for (var i = 0; i < MaxRoundsToFollow && ProtoMan.TryIndex(prototypeId, out var prototype); i++)
        {
            if (prototype.TryComp<HitscanBasicRaycastComponent>(out var raycastComponent, Factory))
                return new NpcShotInfo(raycastComponent.CollisionMask, true, 0f, 0f, pelletSpread, pelletCount);

            var spreads = prototype.TryComp<ProjectileSpreadComponent>(out var spreadComponent, Factory);
            if (spreads)
            {
                pelletSpread = spreadComponent!.Spread;
                pelletCount = spreadComponent.Count;
            }

            if (prototype.TryComp<FixturesComponent>(out var fixturesComponent, Factory) &&
                fixturesComponent.Fixtures.TryGetValue(SharedProjectileSystem.ProjectileFixture, out var fixture))
            {
                // A round that passes what isn't opaque (KsPassesTransparent) only stops at what is, unless aimed at it.
                var mask = (CollisionGroup) fixture.CollisionMask;
                if (prototype.TryComp<KsPassesTransparentComponent>(out var passesTransparent, Factory))
                    mask &= passesTransparent.OpaqueLayers;

                var angle = prototype.TryComp<ProjectileComponent>(out var projectileComponent, Factory) ? projectileComponent.Angle : Angle.Zero;
                return new NpcShotInfo(mask, false, GetHalfWidth(fixture.Shape), GetBackReach(fixture.Shape, angle), pelletSpread, pelletCount);
            }

            if (prototype.TryComp<CartridgeAmmoComponent>(out var cartridgeComponent, Factory))
                prototypeId = cartridgeComponent.Prototype;
            else if (spreads)
                prototypeId = spreadComponent!.Proto;
            else
                break;
        }

        return UnknownShot with { PelletSpread = pelletSpread, PelletCount = pelletCount };
    }

    /// <summary>
    ///     Half the narrow side of a projectile's shape: how far to either side of its line it hits things, flying along its
    ///         long side.
    /// </summary>
    private static float GetHalfWidth(IPhysShape shape)
    {
        if (shape is PhysShapeCircle circle)
            return circle.Radius;

        var bounds = shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
        var halfWidth = MathF.Min(bounds.Width, bounds.Height) / 2f;
        return halfWidth > 0f ? halfWidth : DefaultHalfWidth;
    }

    /// <summary>
    ///     How far a projectile's shape reaches behind its middle, turned <paramref name="angle"/> off the way it flies
    ///         (<see cref="ProjectileComponent.Angle"/>). Unturned, it flies towards its own -Y. Without the skin the engine
    ///         puts on a shape: whoever asks leaves more than that to spare.
    /// </summary>
    private static float GetBackReach(IPhysShape shape, Angle angle)
    {
        var bounds = shape.ComputeAABB(new Robust.Shared.Physics.Transform(Vector2.Zero, angle), 0);
        return MathF.Max(0f, shape is PhysShapeCircle ? bounds.Top : bounds.Top - shape.Radius);
    }
}
