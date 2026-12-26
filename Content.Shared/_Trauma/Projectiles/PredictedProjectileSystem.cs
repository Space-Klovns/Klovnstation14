using Content.Shared.Administration.Logs;
using Content.Shared.Destructible;
using Content.Shared.Effects;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes; // KS14
using Content.Shared.Database;
using Content.Shared.FixedPoint;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Physics.Systems; // KS14
using Robust.Shared.Configuration; // KS14
using Robust.Shared.Prototypes; // KS14
using Content.Shared._KS14.CCVar; // KS14
using Content.Shared.Movement.Components; //KS14
using System.Linq; //KS14
using Content.Shared.Standing; // KS14

namespace Content.Shared._Trauma.Projectiles;

/// <summary>
/// Handles predicting projectile hits.
/// This was previously only done serverside.
/// </summary>
public sealed partial class PredictedProjectileSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SharedColorFlashEffectSystem _color = default!;
    [Dependency] private SharedDestructibleSystem _destructible = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedProjectileSystem _projectile = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!; // KS14
    [Dependency] private _KS14.RayCollision.KsRayCollisionSystem _ksRayCollisionSystem = default!; // KS14
    [Dependency] private IConfigurationManager _config = default!; // KS14
    [Dependency] private IPrototypeManager _prototypeManager = default!; // KS14
    [Dependency] private StandingStateSystem _standingStateSystem = default!; // KS14
    [Dependency] private SharedTransformSystem _transformSystem = default!; // KS14
    [Dependency] private SharedMapSystem _mapSystem = default!; // KS14
    [Dependency] private _KS14.Projectiles.KsProjectileFalloffSystem _ksProjectileFalloffSystem = default!; // KS14
    [Dependency] private _KS14.PredictedSpawning.KsSharedPredictedSpawnSystem _ksPredictedSpawnSystem = default!; // KS14
    [Dependency] private _KS14.Impacts.KsImpactSurfaceSystem _ksImpactSurfaceSystem = default!; // KS14
    [Dependency] private _KS14.Damage.Pending.KsPendingDamageSystem _ksPendingDamageSystem = default!; // KS14
    [Dependency] private _KS14.BloodSpray.BloodSpraySystem _ksBloodSpraySystem = default!; // KS14

    private EntityQuery<ProjectileComponent> _query;
    private EntityQuery<PhysicsComponent> _physicsQuery;
    private EntityQuery<FixturesComponent> _fixturesQuery;

    /// <summary>
    /// KS14, impulse cvar <see cref="KsCCVars"/>.
    /// </summary>
    private float _gunImpulse = 0f;
    /// <summary>
    /// KS14, penetration cvar <see cref="KsCCVars"/>.
    /// </summary>
    private float _gunPenetrationMinShots = 1f;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar/* KS14: OnValueChanged -> Subs.CVar, unsubscribed at shutdown */(_config, KsCCVars.GunImpulseMultiplier, x => _gunImpulse = x, invokeImmediately: true);
        Subs.CVar/* KS14: OnValueChanged -> Subs.CVar, unsubscribed at shutdown */(_config, KsCCVars.GunPenetrationMinShots, x => _gunPenetrationMinShots = x, invokeImmediately: true);
        _query = GetEntityQuery<ProjectileComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _fixturesQuery = GetEntityQuery<FixturesComponent>();

        SubscribeLocalEvent<ProjectileComponent, StartCollideEvent>(OnStartCollide);
        // KS14 start: a round moves more than a tile a tick, and steps over what is thinner than that, or onto it and what is
        //      behind it at once: what it is about to go through is looked for before each step (KsRayCollisionSystem)
        SubscribeLocalEvent<ProjectileComponent, ComponentStartup>(KsOnProjectileStartup);
        SubscribeLocalEvent<ProjectileComponent, MapInitEvent>(KsOnProjectileMapInit);
        SubscribeLocalEvent<ProjectileComponent, _KS14.RayCollision.KsRayCollisionEvent>(KsOnRayCollision);
        KsInitializeDeferredHits();
        // KS14 end
    }

    // KS14 start
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        KsHitDeferred();
    }

    /// <summary>
    ///     Looked ahead of from startup, on a map that is initialised; on one that is not, from its map init
    ///         (<see cref="KsOnProjectileMapInit"/>).
    /// </summary>
    private void KsOnProjectileStartup(Entity<ProjectileComponent> entity, ref ComponentStartup args)
    {
        // Not on a map yet to be initialised, where nothing moves and a save of it would write the component into the
        //      map (UninitializedSaveTest): there it starts with the map. Startup rather than map init alone, as a
        //      client is not told of the map init of what the server sends it.
        if (_mapSystem.IsInitialized(Transform(entity).MapUid))
            _ksRayCollisionSystem.StartChecking(entity, SharedProjectileSystem.ProjectileFixture);
    }

    private void KsOnProjectileMapInit(Entity<ProjectileComponent> entity, ref MapInitEvent args)
    {
        _ksRayCollisionSystem.StartChecking(entity, SharedProjectileSystem.ProjectileFixture);
    }

    /// <summary>
    ///     About to go through something this step: hit it now, from where it was moved up to.
    /// </summary>
    private void KsOnRayCollision(Entity<ProjectileComponent> entity, ref _KS14.RayCollision.KsRayCollisionEvent args)
    {
        DoHit(entity, args.OtherUid);
    }
    // KS14 end

    private void OnStartCollide(EntityUid uid, ProjectileComponent component, ref StartCollideEvent args)
    {
        // This is so entities that shouldn't get a collision are ignored.
        if (args.OurFixtureId != SharedProjectileSystem.ProjectileFixture || !args.OtherFixture.Hard)
            return;

        // KS14: already hit, by looking ahead before this step (KsRayCollisionSystem)
        if (_ksRayCollisionSystem.WasSwept(uid, args.OtherEntity))
            return;

        if (KsTryDeferHit(uid, args.OtherEntity)) // KS14: added, no hit is dealt while a state is applied
            return;

        DoHit((uid, component, args.OurBody), args.OtherEntity, args.OtherFixture);
    }

    /// <summary>
    /// Process a hit for a projectile and a target entity.
    /// This overload uses the first hard fixture on the target,
    /// there should only be 1 hard fixture on a given entity.
    /// Checking multiple hard fixtures would need a collision layer to check against, CBF.
    /// </summary>
    public void DoHit(EntityUid uid, EntityUid target)
    {
        if (!_query.TryComp(uid, out var comp) ||
            !_physicsQuery.TryComp(uid, out var physics) ||
            FindHardFixture(target) is not { } otherFixture)
            return;

        DoHit((uid, comp, physics), target, otherFixture);
    }

    private Fixture? FindHardFixture(EntityUid uid)
    {
        if (!_fixturesQuery.TryComp(uid, out var comp))
            return null;

        foreach (var fixture in comp.Fixtures.Values)
        {
            if (fixture.Hard)
                return fixture;
        }

        return null;
    }

    /// <summary>
    /// Process a hit for a projectile and a target entity.
    /// </summary>
    public void DoHit(Entity<ProjectileComponent, PhysicsComponent> ent, EntityUid target, Fixture otherFixture)
    {
        var (uid, comp, ourBody) = ent;
        if (comp.ProjectileSpent || comp is { Weapon: null, OnlyCollideWhenShot: true })
            return;

        // KS14: a client's kept copy that was reflected leaves what it hits after to the server's
        if (_ksPredictedSpawnSystem.IsHandedOver(uid))
            return;

        // KS14: one meant to cross what cannot be damaged (PA particles, the containment field) does not count it as a hit
        if (comp.KsPassesUndamageable && !HasComp<DamageableComponent>(target))
            return;

        // KS14 start: on a client, only what it predicts hits anything. Anyone else's shot, and the hidden server copy of
        //      its own, is the server's to resolve: a hit made here dealt damage the next state put back, and the server's
        //      hit dealt again (health flickered), and left the copy spent, which no state undoes.
        var keptCopy = _ksPredictedSpawnSystem.IsKeptLocally(uid);
        if (_net.IsClient && !keptCopy && !IsClientSide(uid) && !ourBody.Predict)
            return;
        // KS14 end

        // it's here so this check is only done once before possible hit
        var attemptEv = new ProjectileReflectAttemptEvent(uid, comp, false);
        RaiseLocalEvent(target, ref attemptEv);
        if (attemptEv.Cancelled)
        {
            _projectile.SetShooter(uid, comp, target);
            // KS14 start: added
            var reflectedEv = new _KS14.Projectiles.KsProjectileReflectedEvent(target);
            RaiseLocalEvent(uid, ref reflectedEv);
            // KS14 end
            return;
        }

        var shooter = comp.Shooter;
        // KS14 start: damage falloff by distance flown
        var falloffMultiplier = _ksProjectileFalloffSystem.GetMultiplier(uid, _transformSystem.GetMapCoordinates(uid));
        var ev = new ProjectileHitEvent(comp.Damage * _damageable.UniversalProjectileDamageModifier * falloffMultiplier, target, shooter, KsPreviewOnly: keptCopy);
        // KS14 end
        RaiseLocalEvent(uid, ref ev);

        var otherName = ToPrettyString(target);
        var damageRequired = _destructible.DestroyedAt(target);

        //KS14 pen start
        bool isAMob = HasComp<MobCollisionComponent>(target);
        if (comp.PenetrationThreshold > 0 && !isAMob) damageRequired /= _gunPenetrationMinShots;

        // Nothing to damage is still something hit: the round is spent on it below, as on anything it fails to damage. This
        //      returned here, and a round went on through any hard thing with no DamageableComponent.
        TryComp<DamageableComponent>(target, out var damageable);
        //KS14 pen end

        // KS14 Impact start
        // dont really like this but whatever
        if (_net.IsServer &&
            ent.Comp2.FixturesMass > float.Epsilon &&
            _standingStateSystem.IsDown(target))
            _physicsSystem.ApplyLinearImpulse(target, ent.Comp2.Momentum * _gunImpulse);
        // KS14 Impact end

        // KS14 - demonic penetrationcode start
        var multiplier = FixedPoint2.Zero;
        var maxmultiplier = FixedPoint2.Zero;
        var adjustedDamage = new DamageSpecifier();
        if (comp.PenetrationThreshold > 0 && !isAMob)
        {
            DamageModifierSetPrototype? targetDamageModifiers = null;
            if (damageable?.DamageModifierSetId != null)
            {
                _prototypeManager.Resolve(damageable.DamageModifierSetId, out targetDamageModifiers);
            }

            var multiplierValue = CalculateMultiplier(ev.Damage, targetDamageModifiers, damageRequired.Float());
            var maxMultiplierValue = CalculateMultiplier(ev.Damage, targetDamageModifiers, comp.PenetrationThreshold.Float() - comp.PenetrationAmount.Float());

            if (!IsFinite(multiplierValue) || !IsFinite(maxMultiplierValue))
            {
                multiplierValue = 0f;
                maxMultiplierValue = 0f;
            }

            multiplier = multiplierValue;
            maxmultiplier = maxMultiplierValue;
            var quantizedMultiplier = QuantizeMultiplier(multiplierValue);
            var quantizedMaxMultiplier = QuantizeMultiplier(maxMultiplierValue);
            adjustedDamage = ev.Damage * FixedPoint2.Min(quantizedMultiplier, quantizedMaxMultiplier);
        }
        // KS14 - demonic penetrationcode end

        var deleted = Deleted(target);

        // KS14 start: a client's kept copy of its own shot works out what the hit would deal and deals none of it. Nothing
        //      about a kept copy is re-predicted, so damage it dealt was put back by the next state and dealt again by the
        //      server's hit: the target's health flickered. What follows (going through, the impact) uses the amount.
        var damageToDeal = !adjustedDamage.Empty ? adjustedDamage : ev.Damage;
        DamageSpecifier damage;
        bool damaged;
        if (keptCopy)
        {
            damage = _damageable.PreviewDamage((target, damageable), damageToDeal, ignoreResistances: comp.IgnoreResistances, origin: shooter);
            damaged = !damage.Empty;

            // What the hit shows at once (its blood) plays off this, as it played off the damage when that was dealt here.
            if (damaged)
            {
                // Shown at once, as pending until the server's hit of this shot deals it (KsPendingDamageSystem).
                if (_ksPredictedSpawnSystem.GetKeptShotId(uid) is { } shotId)
                    _ksPendingDamageSystem.Add(target, damage, shotId);

                var previewedEv = new _KS14.Damage.Events.KsPreviewedDamageEvent(damage, shooter);
                using (_ksBloodSpraySystem.BeginHit(_ksPredictedSpawnSystem.GetShotSeed(uid), kept: true))
                    RaiseLocalEvent(target, ref previewedEv);
            }
        }
        else
        {
            // The blood this sprays is rolled from the shot, as its user's kept copy rolled it, not from this tick.
            using (_ksBloodSpraySystem.BeginHit(_ksPredictedSpawnSystem.GetShotSeed(uid), kept: false))
                damaged = _damageable.TryChangeDamage((target, damageable), damageToDeal, out damage, comp.IgnoreResistances, origin: shooter);
        }
        // KS14 end

        if (damaged /* KS14: _damageable.TryChangeDamage(...) -> either of the above */ && Exists(shooter)) //KS14
        {
            if (!deleted && _net.IsServer) // intentionally not predicting so you know if color flashes its 100% a hit
            {
                _color.RaiseEffect(Color.Red, new List<EntityUid> { target }, Filter.Pvs(target, entityManager: EntityManager));
            }

            _adminLogger.Add(LogType.BulletHit,
                LogImpact.Medium,
                $"Projectile {ToPrettyString(uid):projectile} shot by {ToPrettyString(shooter):user} hit {otherName:target} and dealt {damage:damage} damage");

            comp.ProjectileSpent = !TryPenetrate((uid, comp), damage, damageRequired, ev.Damage.GetTotal() /* KS14: added arg */);
            if (!comp.ProjectileSpent && !KsTryContinuePenetrating((uid, comp), target)) comp.ProjectileSpent = true; // KS14: something the round went through can take it elsewhere (a crew vehicle's interior)
        }
        else
        {
            comp.ProjectileSpent = true;
        }

        // KS14 start: networked, so that a hit this client predicted is undone by the next state and made again
        if (!keptCopy)
            Dirty(uid, comp);
        // KS14 end

        // KS14 start: the server's copy's hit is sent to its user; a kept client copy's plays at once, unless that hit already did
        var playImpact = _ksPredictedSpawnSystem.ClaimImpact(uid, target);
        var worldDirection = _physicsSystem.GetMapLinearVelocity(uid, ourBody);
        _ksPredictedSpawnSystem.OnProjectileHit((uid, comp), target, damage, ev.Damage, worldDirection);
        // KS14 end

        if (!deleted)
        {
            // KS14 start: once for a kept client copy, whose hit can land on a re-predicted tick. TGMC's per-surface impact
            //      particles and ricochets, client only; armour that soaked the hit plays its own sound instead of the hit's
            if (playImpact && _ksPredictedSpawnSystem.IsFirstTimePredicted(uid))
            {
                var hitsArmor = TryComp(uid, out TransformComponent? impactTransform) &&
                                _ksImpactSurfaceSystem.PlayImpact(target, impactTransform.Coordinates, worldDirection, ev.Damage, damage);
                if (!hitsArmor)
                    _gun.PlayImpactSound(target, damage, comp.SoundHit, comp.ForceSound, once: true);
            }
            // KS14 end

            if (!ourBody.LinearVelocity.IsLengthZero() && _ksPredictedSpawnSystem.IsFirstTimePredicted(uid) /* KS14: _timing.IsFirstTimePredicted -> once for a kept client copy, whose hit can land on a re-predicted tick */)
                _recoil.KickCamera(target, ourBody.LinearVelocity.Normalized());
        }

        if (comp.DeleteOnCollide && comp.ProjectileSpent)
            _ksPredictedSpawnSystem.PredictedQueueDelDeferrable/* KS14: PredictedQueueDel -> deferred for a kept client copy hit during a state reset */(uid);

        if (comp.ImpactEffect != null && TryComp(uid, out TransformComponent? xform) && _ksPredictedSpawnSystem.IsFirstTimePredicted(uid) /* KS14: _timing.IsFirstTimePredicted -> as above */ && playImpact /* KS14: added, as above */ && _ksImpactSurfaceSystem.ShowsProjectileImpactEffect(target) /* KS14: added, no sparks on flesh */)
        {
            RaiseLocalEvent(new ImpactEffectEvent(comp.ImpactEffect, GetNetCoordinates(xform.Coordinates)));
        }
    }

    private bool TryPenetrate(Entity<ProjectileComponent> projectile, DamageSpecifier damage, FixedPoint2 damageRequired, FixedPoint2 baseDamage /* KS14: added param */)
    {
        // If penetration is to be considered, we need to do some checks to see if the projectile should stop.
        if (projectile.Comp.PenetrationThreshold == 0)
            return false;

        // If a damage type is required, stop the bullet if the hit entity doesn't have that type.
        if (projectile.Comp.PenetrationDamageTypeRequirement != null)
        {
            foreach (var requiredDamageType in projectile.Comp.PenetrationDamageTypeRequirement)
            {
                if (damage.DamageDict.ContainsKey(requiredDamageType))
                    continue;

                return false;
            }
        }

        // If the object won't be destroyed, it "tanks" the penetration hit.
        if (damage.GetTotal() < damageRequired)
        {
            return false;
        }

        // If the object won't be destroyed, it "tanks" the penetration hit.
        if (FixedPoint2.Abs(damageRequired - damage.GetTotal()) > FixedPoint2.New(1) + baseDamage * 0.01f /* KS14: added, what rounding the multiplier up to 0.01 can add */) //KS14, ugly code accounting for inaccuracies
        {
            return false;
        }

        if (!projectile.Comp.ProjectileSpent)
        {
            projectile.Comp.PenetrationAmount += damageRequired;
            // The projectile has dealt enough damage to be spent.
            if (projectile.Comp.PenetrationAmount >= projectile.Comp.PenetrationThreshold)
            {
                return false;
            }
        }

        return true;
    }

    // KS14 penetration demoncode start
    /// <summary>
    /// Calculates the multiplier needed to reach the requested effective damage.
    /// This uses the same exact per-damage-type branch logic as the Python reference solver.
    /// </summary>
    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    public static FixedPoint2 QuantizeMultiplier(float multiplier)
    {
        if (!IsFinite(multiplier) || multiplier <= 0f)
            return FixedPoint2.Zero;

        return FixedPoint2.NewCeiling(multiplier);
    }

    public float CalculateMultiplier(
        DamageSpecifier damage,
        DamageModifierSet? modifierSet,
        float requiredEffectiveDamage)
    {
        if (!IsFinite(requiredEffectiveDamage) || requiredEffectiveDamage <= 0f)
            return 0f;

        if (modifierSet == null)
        {
            var totalDamage = damage.GetTotal().Float();
            return IsFinite(totalDamage) && totalDamage > 0f ? requiredEffectiveDamage / totalDamage : 0f; // KS14: totalDamage / requiredEffectiveDamage -> inverted, the multiplier that makes the damage equal the required amount
        }

        var typeData = new List<(float BaseDamage, float FlatReduction, float PercentileMultiplier, float ZeroThreshold, float SwitchThreshold)>();
        var breakpoints = new HashSet<float> { 0f };

        foreach (var (type, baseFp) in damage.DamageDict)
        {
            float baseDamage = baseFp.Float();
            if (baseDamage <= 0f)
                continue;

            float flatReduction = 0f;
            float percentileResistCoeff = 1f;

            if (modifierSet != null)
            {
                modifierSet.FlatReductions.TryGetValue(type, out flatReduction);

                // A type with no coefficient is not resisted; one of zero is resisted entirely, and adds nothing.
                if (modifierSet.Coefficients.TryGetValue(type, out var coefficient))
                    percentileResistCoeff = coefficient;
            }

            float flatPen = 0f;
            float percentPen = 0f;

            damage.FlatPenetration?.TryGetValue(type, out flatPen);
            damage.PercentilePenetration?.TryGetValue(type, out percentPen);

            if (!damage.DisableCrossInteraction)
                flatReduction *= 1f - percentPen;

            if (flatReduction > 0f)
                flatReduction = Math.Max(0f, flatReduction - flatPen);
            else
                flatReduction -= flatPen;

            float percentileMultiplier = 1f - (1f - percentileResistCoeff) * (1f - percentPen);

            float zeroThreshold = flatReduction > 0f ? flatReduction / baseDamage : 0f;
            float switchThreshold = flatReduction > 0f && percentileMultiplier < 1f
                ? flatReduction / (baseDamage * (1f - percentileMultiplier))
                : float.PositiveInfinity;

            breakpoints.Add(zeroThreshold);
            if (switchThreshold != float.PositiveInfinity && switchThreshold > 0f)
                breakpoints.Add(switchThreshold);

            typeData.Add((baseDamage, flatReduction, percentileMultiplier, zeroThreshold, switchThreshold));
        }

        var sortedBreakpoints = breakpoints
            .Where(x => x >= 0f && x != float.PositiveInfinity)
            .OrderBy(x => x)
            .ToList();

        if (sortedBreakpoints.Count == 0)
            return 0f;

        float EvaluateTotalDamage(float multiplier)
        {
            if (!IsFinite(multiplier))
                return float.NaN;

            float totalDamage = 0f;
            foreach (var (baseDamage, flatReduction, percentileMultiplier, _, _) in typeData)
            {
                float flatValue = Math.Max(0f, baseDamage * multiplier - flatReduction);
                float percentileValue = baseDamage * multiplier * percentileMultiplier;
                float contribution = Math.Min(flatValue, percentileValue);
                if (!IsFinite(contribution))
                    return float.NaN;

                totalDamage += contribution;
            }

            return IsFinite(totalDamage) ? totalDamage : float.NaN;
        }

        float previousMultiplier = 0f;
        float previousDamage = EvaluateTotalDamage(previousMultiplier);
        if (!IsFinite(previousDamage))
        {
            return 0f;
        }

        foreach (var nextMultiplier in sortedBreakpoints)
        {
            if (nextMultiplier <= previousMultiplier)
                continue;

            float nextDamage = EvaluateTotalDamage(nextMultiplier);
            if (!IsFinite(nextDamage))
            {
                break;
            }

            if (previousDamage >= requiredEffectiveDamage)
                return previousMultiplier;

            if (requiredEffectiveDamage <= nextDamage)
            {
                if (Math.Abs(nextDamage - previousDamage) < 1e-6f)
                    return nextMultiplier;

                var interpolatedMultiplier = previousMultiplier + (requiredEffectiveDamage - previousDamage) * (nextMultiplier - previousMultiplier) / (nextDamage - previousDamage);
                return IsFinite(interpolatedMultiplier) ? interpolatedMultiplier : 0f;
            }

            previousMultiplier = nextMultiplier;
            previousDamage = nextDamage;
        }

        if (previousDamage >= requiredEffectiveDamage)
            return previousMultiplier;

        float stepMultiplier = previousMultiplier + Math.Max(1f, requiredEffectiveDamage);
        float stepDamage = EvaluateTotalDamage(stepMultiplier);
        if (!IsFinite(stepDamage))
        {
            return 0f;
        }

        if (Math.Abs(stepDamage - previousDamage) < 1e-6f)
            return previousMultiplier;

        var finalMultiplier = previousMultiplier + (requiredEffectiveDamage - previousDamage) * (stepMultiplier - previousMultiplier) / (stepDamage - previousDamage);
        return IsFinite(finalMultiplier) ? finalMultiplier : 0f;
    }
    //KS14 penetration demoncode end
}
