using Content.Shared._KS14.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.ZLevel.Physics;

/// <summary>
///     What coming down on a floor does: the thud, the damage of a hard landing, and whatever happens to those it
///         came down on. When and where something lands is <see cref="KsZLevelPhysicsSystem"/>'s to say.
/// </summary>
public sealed partial class KsZLevelLandingSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsZLevelPhysicsSystem _zLevelPhysicsSystem = default!;
    [Dependency] private SharedMoverController _moverController = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     Damage dealt per z-level per second of impact speed over
    ///         <see cref="KsCCVars.ZLevelTransitImpactVelocity"/>. Ignores resistances.
    /// </summary>
    private static readonly DamageSpecifier ImpactDamage = new()
    {
        DamageDict = new()
        {
            { "Blunt", FixedPoint2.New(38) },
        },
    };

    /// <summary>
    ///     Damage dealt to whatever a solid entity lands on top of, per z-level per second of impact speed over
    ///         <see cref="KsCCVars.ZLevelTransitImpactVelocity"/>. Resistances apply.
    /// </summary>
    private static readonly DamageSpecifier CrushDamage = new()
    {
        DamageDict = new()
        {
            { "Blunt", FixedPoint2.New(65) },
        },
    };

    private readonly HashSet<Entity<FixturesComponent>> _crushTargets = [];

    private TimeSpan _crushStun;
    private float _transitImpactVelocity;
    private float _landingFootstepVolume;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.ZLevelTransitImpactVelocity, value => _transitImpactVelocity = value, true);
        Subs.CVar(_configurationManager, KsCCVars.ZLevelTransitCrushStun, value => _crushStun = TimeSpan.FromSeconds(value), true);
        Subs.CVar(_configurationManager, KsCCVars.ZLevelTransitLandingFootstepVolume, value => _landingFootstepVolume = value, true);
    }

    /// <summary>
    ///     Ends the transit of something that has just reached a floor, with everything that follows from it.
    /// </summary>
    /// <param name="impactSpeed">How fast it was falling, in z-levels per second. Never negative.</param>
    public void Land(EntityUid uid, float impactSpeed)
    {
        // One step, on the surface it came down on, louder than a walked one. Resolved through the ordinary
        //      footstep chain rather than a sound of its own, so shoes, puddles, catwalks and everything else
        //      that colours a footstep colours this too.
        // Played on both sides, before the server-only split below: predicted audio is what puts the thud on
        //      the landing tick for whoever is falling rather than half an RTT after it.
        _moverController.TryPlayFootstep(uid, volumeModifier: _landingFootstepVolume, pitch: 0.6f);

        // Landing itself is predicted so the client stops the sprite in the right place, but its consequences
        //      are not: re-prediction would re-fire them on every rollback tick.
        if (!_netManager.IsServer)
        {
            _zLevelPhysicsSystem.StopTransit(uid);
            return;
        }

        // Clamped because a subscriber is free to force Damaging on an impact under the threshold, and a
        //      negative specifier applied with ignoreResistances would heal rather than hurt.
        var overThreshold = MathF.Max(0f, impactSpeed - _transitImpactVelocity);

        var attemptEvent = new KsZLevelLandAttemptEvent(impactSpeed, impactSpeed >= _transitImpactVelocity);
        RaiseLocalEvent(uid, ref attemptEvent);

        if (attemptEvent.Damaging)
        {
            _damageableSystem.TryChangeDamage(
                uid,
                ImpactDamage * overThreshold,
                ignoreResistances: true
            );

            // Ignoring resistances means this can outright destroy or gib whatever just landed.
            if (TerminatingOrDeleted(uid))
                return;
        }

        // Ended before the land event rather than after it, so that a subscriber can bounce or relaunch the
        //      entity with TryStartTransit without the transit it just started being torn straight back down.
        // It also has to stop transiting before the crush below, because KsZLevelTransitRestrictionSystem vetoes
        //      every contact while the component is attached - asking the collision question first would always say no.
        _zLevelPhysicsSystem.StopTransit(uid);

        // Deliberately not gated on the faller taking damage itself: talking its own impact damage out of
        //      existence should not also spare whatever it came down on.
        if (overThreshold > 0f)
            CrushLandingTargets(uid, impactSpeed, overThreshold);

        if (TerminatingOrDeleted(uid))
            return;

        var landEvent = new KsZLevelLandEvent(impactSpeed, attemptEvent.Damaging);
        RaiseLocalEvent(uid, ref landEvent);
    }

    /// <summary>
    ///     Damages and stuns whatever a solid entity has just landed on top of.
    /// </summary>
    /// <remarks>
    ///     A transiting entity has its contacts vetoed, so a fall raises no collisions of its own and there is
    ///         nothing to react to - whatever it came down on has to be looked up at the moment of impact, and
    ///         then asked whether a collision would have been allowed at all.
    /// </remarks>
    private void CrushLandingTargets(EntityUid uid, float impactSpeed, float overThreshold)
    {
        // Something with no hard fixtures lands on nothing: it passes through whatever is underneath exactly
        //      as it passed through everything on the way down.
        if (!_fixturesQuery.TryGetComponent(uid, out var fixturesComponent) ||
            !_physicsQuery.TryGetComponent(uid, out var physicsComponent) ||
            !HasHardFixture(fixturesComponent))
            return;

        var transformComponent = Transform(uid);

        _crushTargets.Clear();
        _entityLookupSystem.GetEntitiesIntersecting(
            transformComponent.MapID,
            _physicsSystem.GetWorldAABB(uid, fixturesComponent),
            _crushTargets,
            LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Uncontained
        );

        if (_crushTargets.Count == 0)
            return;

        // Taken out of the shared set before a single event is raised, because the loop below raises four kinds
        //      of them and a subscriber is free to land something else - which comes straight back through here
        //      and clears the set this loop would be standing in. The lookup above is reentrancy-safe on its own
        //      since nothing is raised while it fills; only the walk needs a copy of its own.
        var crushTargets = new List<Entity<FixturesComponent>>(_crushTargets);

        // Both events say only what landed and how hard, neither of which varies from one target to the next,
        //      so one instance of each serves the whole landing.
        var crushAttemptEvent = new KsZLevelCrushAttemptEvent(uid, impactSpeed);
        var crushedEvent = new KsZLevelCrushedEvent(uid, impactSpeed);

        foreach (var target in crushTargets)
        {
            if (target.Owner == uid ||
                TerminatingOrDeleted(target.Owner) ||
                !_physicsQuery.TryGetComponent(target.Owner, out var targetPhysicsComponent) ||
                !WouldHardFixturesCollide(
                    (uid, fixturesComponent, physicsComponent),
                    (target.Owner, target.Comp, targetPhysicsComponent)))
                continue;

            // Reused, so one target vetoing its own crush must not go on to spare everything after it.
            crushAttemptEvent.Cancelled = false;
            RaiseLocalEvent(target.Owner, ref crushAttemptEvent);

            if (crushAttemptEvent.Cancelled)
                continue;

            // Resistances apply here, unlike the faller's own impact damage: armour ought to help against
            //      having something dropped on you.
            _damageableSystem.TryChangeDamage(target.Owner, CrushDamage * overThreshold, origin: uid);
            _stunSystem.TryAddParalyzeDuration(target.Owner, _crushStun);

            if (TerminatingOrDeleted(target.Owner))
                continue;

            // Fully readonly, so no subscriber can leave anything behind for the next target.
            RaiseLocalEvent(target.Owner, ref crushedEvent);
        }
    }

    private static bool HasHardFixture(FixturesComponent fixturesComponent)
    {
        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (fixture.Hard)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a pair of hard fixtures on these two entities would have been allowed to touch.
    /// </summary>
    /// <remarks>
    ///     The hardness and layer/mask tests are the cheap prefilter the broadphase runs first. Raising
    ///         <see cref="PreventCollideEvent"/> on both bodies afterwards, exactly as the engine does when it
    ///         decides whether to build a contact, is what picks up everything else that gets a say - buckling,
    ///         open doors, faction collision, projectile targeting - so a crush is refused wherever a real
    ///         collision would have been refused, without this having to know any of those rules itself.
    /// </remarks>
    private bool WouldHardFixturesCollide(
        Entity<FixturesComponent, PhysicsComponent> entity,
        Entity<FixturesComponent, PhysicsComponent> otherEntity)
    {
        foreach (var fixture in entity.Comp1.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            foreach (var otherFixture in otherEntity.Comp1.Fixtures.Values)
            {
                if (!otherFixture.Hard)
                    continue;

                if ((fixture.CollisionMask & otherFixture.CollisionLayer) == 0x0 &&
                    (otherFixture.CollisionMask & fixture.CollisionLayer) == 0x0)
                    continue;

                var preventCollideEvent = new PreventCollideEvent(
                    entity.Owner, otherEntity.Owner, entity.Comp2, otherEntity.Comp2, fixture, otherFixture);
                RaiseLocalEvent(entity.Owner, ref preventCollideEvent);

                if (preventCollideEvent.Cancelled)
                    continue;

                preventCollideEvent = new PreventCollideEvent(
                    otherEntity.Owner, entity.Owner, otherEntity.Comp2, entity.Comp2, otherFixture, fixture);
                RaiseLocalEvent(otherEntity.Owner, ref preventCollideEvent);

                if (preventCollideEvent.Cancelled)
                    continue;

                return true;
            }
        }

        return false;
    }
}
