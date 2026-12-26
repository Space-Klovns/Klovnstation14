using Content.Shared._KS14.Projectiles;
using Content.Shared._KS14.Projectiles.Penetration;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Components;
using Content.Shared.Projectiles;

namespace Content.Shared._Trauma.Projectiles;

public sealed partial class PredictedProjectileSystem
{
    /// <summary>
    ///     A round that has just penetrated <paramref name="target"/> asks it whether it goes on from here
    ///         (<see cref="KsProjectilePenetrateAttemptEvent"/>): something it went through can take it elsewhere instead,
    ///         such as a crew vehicle's interior.
    /// </summary>
    /// <returns>Whether the round flies on where it is.</returns>
    private bool KsTryContinuePenetrating(Entity<ProjectileComponent> projectile, EntityUid target)
    {
        var velocity = _physicsQuery.TryComp(projectile.Owner, out var physicsComponent)
            ? _physicsSystem.GetMapLinearVelocity(projectile.Owner, physicsComponent)
            : default;

        var ev = new KsProjectilePenetrateAttemptEvent(projectile.Owner, velocity, _transformSystem.GetMapCoordinates(projectile.Owner));
        RaiseLocalEvent(target, ref ev);
        return !ev.Cancelled;
    }

    /// <summary>
    ///     What of <paramref name="hitDamage"/> a round deals <paramref name="target"/>. One that penetrates deals a thing
    ///         no more than breaking it takes, or than it has left in it; to a mob, and by any other round, all of it is dealt.
    /// </summary>
    /// <param name="damageRequired">What it takes to break the target, lessened here for a round that penetrates.</param>
    private DamageSpecifier KsWorkOutPenetration(ProjectileComponent projectileComponent, Entity<DamageableComponent?> target, DamageSpecifier hitDamage, ref FixedPoint2 damageRequired)
    {
        if (projectileComponent.PenetrationThreshold <= 0 || HasComp<MobCollisionComponent>(target))
            return hitDamage;

        damageRequired /= _gunPenetrationMinShots;

        DamageModifierSetPrototype? targetDamageModifiers = null;
        if (target.Comp?.DamageModifierSetId != null)
            _prototypeManager.Resolve(target.Comp.DamageModifierSetId, out targetDamageModifiers);

        var breakingMultiplier = KsPenetrationMath.CalculateMultiplier(hitDamage, targetDamageModifiers, damageRequired.Float());
        var remainingMultiplier = KsPenetrationMath.CalculateMultiplier(hitDamage, targetDamageModifiers, projectileComponent.PenetrationThreshold.Float() - projectileComponent.PenetrationAmount.Float());

        // An infinite one, either way, is a target that nothing gets through.
        if (!float.IsFinite(breakingMultiplier) || !float.IsFinite(remainingMultiplier))
            breakingMultiplier = remainingMultiplier = 0f;

        var adjustedDamage = hitDamage * FixedPoint2.Min(KsPenetrationMath.QuantizeMultiplier(breakingMultiplier), KsPenetrationMath.QuantizeMultiplier(remainingMultiplier));
        return adjustedDamage.Empty ? hitDamage : adjustedDamage;
    }
}
