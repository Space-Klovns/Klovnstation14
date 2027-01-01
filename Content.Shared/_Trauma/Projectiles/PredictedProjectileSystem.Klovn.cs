using Content.Shared._KS14.BloodSpray;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Damage.Pending;
using Content.Shared._KS14.Impacts;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared._KS14.Projectiles;
using Content.Shared._KS14.RayCollision;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Shared._Trauma.Projectiles;

public sealed partial class PredictedProjectileSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private KsRayCollisionSystem _ksRayCollisionSystem = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private KsProjectileFalloffSystem _ksProjectileFalloffSystem = default!;
    [Dependency] private KsSharedPredictedSpawnSystem _ksPredictedSpawnSystem = default!;
    [Dependency] private KsImpactSurfaceSystem _ksImpactSurfaceSystem = default!;
    [Dependency] private KsPendingDamageSystem _ksPendingDamageSystem = default!;
    [Dependency] private BloodSpraySystem _ksBloodSpraySystem = default!;

    /// <seealso cref="KsCCVars.GunImpulseMultiplier"/>
    private float _gunImpulse = 0f;

    /// <seealso cref="KsCCVars.GunPenetrationMinShots"/>
    private float _gunPenetrationMinShots = 1f;

    private void KsInitialize()
    {
        Subs.CVar(_config, KsCCVars.GunImpulseMultiplier, x => _gunImpulse = x, invokeImmediately: true);
        Subs.CVar(_config, KsCCVars.GunPenetrationMinShots, x => _gunPenetrationMinShots = x, invokeImmediately: true);
        KsInitializeDeferredHits();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        KsHitDeferred();
    }

    // A round moves more than a tile a tick, and steps over what is thinner than that, or onto it and what is behind it at
    //      once: what it is about to go through is looked for before each step (KsRayCollisionSystem).

    /// <summary>
    ///     Looked ahead of from startup, on a map that is initialised; on one that is not, from its map init
    ///         (<see cref="KsOnProjectileMapInit"/>).
    /// </summary>
    [SubscribeLocalEvent]
    private void KsOnProjectileStartup(Entity<ProjectileComponent> entity, ref ComponentStartup args)
    {
        // Not on a map yet to be initialised, where nothing moves and a save of it would write the component into the
        //      map (UninitializedSaveTest): there it starts with the map. Startup rather than map init alone, as a
        //      client is not told of the map init of what the server sends it.
        if (_mapSystem.IsInitialized(Transform(entity).MapUid))
            _ksRayCollisionSystem.StartChecking(entity, SharedProjectileSystem.ProjectileFixture);
    }

    [SubscribeLocalEvent]
    private void KsOnProjectileMapInit(Entity<ProjectileComponent> entity, ref MapInitEvent args)
    {
        _ksRayCollisionSystem.StartChecking(entity, SharedProjectileSystem.ProjectileFixture);
    }

    /// <summary>
    ///     About to go through something this step: hit it now, from where it was moved up to.
    /// </summary>
    [SubscribeLocalEvent]
    private void KsOnRayCollision(Entity<ProjectileComponent> entity, ref KsRayCollisionEvent args)
    {
        DoHit(entity, args.OtherUid);
    }
}
