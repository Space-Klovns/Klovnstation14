using System.Numerics;
using Content.Shared._KS14.Damage.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Components;

namespace Content.Shared._Trauma.Projectiles;

public sealed partial class PredictedProjectileSystem
{
    /// <summary>
    ///     Whether a projectile that touched <paramref name="target"/> is to hit it, here.
    /// </summary>
    private bool KsMayHit(Entity<ProjectileComponent, PhysicsComponent> projectile, EntityUid target, bool keptCopy)
    {
        if (KsIsLeavingBehind((projectile.Owner, projectile.Comp1), target))
            return false;

        // One meant to cross what cannot be damaged (PA particles, the containment field) does not count it as a hit.
        if (projectile.Comp1.KsPassesUndamageable && !HasComp<DamageableComponent>(target))
            return false;

        // On a client, only what it predicts hits anything. Anyone else's shot, and the hidden server copy of its own, is
        //      the server's to resolve: a hit made here dealt damage the next state put back, and the server's hit dealt
        //      again (health flickered), and left the copy spent, which no state undoes.
        return _net.IsServer || keptCopy || IsClientSide(projectile) || projectile.Comp2.Predict;
    }

    /// <summary>
    ///     How near to where it was reflected a projectile can still reach into what stands beside its reflector.
    /// </summary>
    private const float KsReflectionSpotRadius = 1f;

    /// <summary>
    ///     Whether a projectile just reflected is flying away from <paramref name="target"/>, which it touches. It is turned round
    ///         on the spot, up against its reflector, and its shape then reaches into what stands beside that: the next wall
    ///         along reflected it a second time, back into the first. Anywhere else what it touches is a hit as ever: a round
    ///         on its way out of a vehicle starts in the hull it is to hole.
    /// </summary>
    private bool KsIsLeavingBehind(Entity<ProjectileComponent> projectile, EntityUid target)
    {
        if (projectile.Comp.KsReflectedAt is not { } reflectedAt ||
            !_transformSystem.GetMapCoordinates(projectile).InRange(reflectedAt, KsReflectionSpotRadius))
            return false;

        var position = _transformSystem.GetWorldPosition(projectile);
        var nearest = _entityLookupSystem.GetWorldAABB(target).ClosestPoint(position);
        return Vector2.Dot(_physicsSystem.GetMapLinearVelocity(projectile), nearest - position) < 0f;
    }

    /// <summary>
    ///     A round pushes what is lying down, by its momentum.
    /// </summary>
    private void KsPushDowned(EntityUid target, PhysicsComponent projectileBody)
    {
        if (_net.IsServer &&
            projectileBody.FixturesMass > float.Epsilon &&
            _standingStateSystem.IsDown(target))
            _physicsSystem.ApplyLinearImpulse(target, projectileBody.Momentum * _gunImpulse);
    }

    /// <summary>
    ///     Deals a hit's damage, or, for a client's kept copy of its own shot, works out what it would deal and deals none of
    ///         it. Nothing about a kept copy is re-predicted, so damage it dealt was put back by the next state and dealt
    ///         again by the server's hit: the target's health flickered.
    /// </summary>
    /// <param name="damage">What got through, or would: going through the target and the impact use it either way.</param>
    /// <returns>Whether anything did.</returns>
    private bool KsDealOrPreview(Entity<ProjectileComponent> projectile, Entity<DamageableComponent?> target, DamageSpecifier damageToDeal, EntityUid? shooterUid, bool keptCopy, out DamageSpecifier damage)
    {
        // The blood this sprays is rolled from the shot, so that the server's is rolled as its user's kept copy rolled it,
        //      not from this tick.
        var shotSeed = _ksPredictedSpawnSystem.GetShotSeed(projectile);
        if (!keptCopy)
        {
            using (_ksBloodSpraySystem.BeginHit(shotSeed, kept: false))
                return _damageable.TryChangeDamage(target, damageToDeal, out damage, projectile.Comp.IgnoreResistances, origin: shooterUid);
        }

        damage = _damageable.PreviewDamage(target, damageToDeal, ignoreResistances: projectile.Comp.IgnoreResistances, origin: shooterUid);
        if (damage.Empty)
            return false;

        // Shown at once, as pending until the server's hit of this shot deals it (KsPendingDamageSystem).
        if (_ksPredictedSpawnSystem.GetKeptShotId(projectile) is { } shotId)
            _ksPendingDamageSystem.Add(target, damage, shotId);

        // What the hit shows at once (its blood) plays off this, as it played off the damage when that was dealt here.
        var previewedEv = new KsPreviewedDamageEvent(damage, shooterUid);
        using (_ksBloodSpraySystem.BeginHit(shotSeed, kept: true))
            RaiseLocalEvent(target, ref previewedEv);

        return true;
    }

    /// <summary>
    ///     Plays TGMC's per-surface impact particles and ricochets, client only, and the hit's sound, unless armour that
    ///         soaked it plays its own. Once for a kept client copy, whose hit can land on a re-predicted tick.
    /// </summary>
    private void KsPlayHit(Entity<ProjectileComponent> projectile, EntityUid target, DamageSpecifier damage, DamageSpecifier hitDamage, Vector2 worldDirection)
    {
        if (!_ksPredictedSpawnSystem.IsFirstTimePredicted(projectile))
            return;

        var hitsArmor = TryComp(projectile, out TransformComponent? transformComponent) &&
                        _ksImpactSurfaceSystem.PlayImpact(target, transformComponent.Coordinates, worldDirection, hitDamage, damage);
        if (!hitsArmor)
            _gun.PlayImpactSound(target, damage, projectile.Comp.SoundHit, projectile.Comp.ForceSound, once: true);
    }
}
