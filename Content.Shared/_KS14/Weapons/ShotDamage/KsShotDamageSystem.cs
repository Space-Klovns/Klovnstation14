using Content.Shared.Projectiles;

namespace Content.Shared._KS14.Weapons.ShotDamage;

/// <summary>
///     Scales what a projectile deals for the one shot it is fired in. A projectile that is its own ammo (an arrow, a syringe)
///         is picked up and fired again, and a client fires its own once more on every re-predicted tick: a multiplier
///         written straight to its damage stayed on it, and the next one came on top.
/// </summary>
public sealed partial class KsShotDamageSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsShotDamageComponent> _shotDamageQuery = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;

    [SubscribeLocalEvent]
    private void OnProjectileShotBegins(Entity<KsShotDamageComponent> entity, ref KsProjectileShotBeginsEvent args)
    {
        if (_projectileQuery.TryComp(entity.Owner, out var projectileComponent))
            projectileComponent.Damage = entity.Comp.UnmodifiedDamage;

        RemComp(entity.Owner, entity.Comp);
    }

    /// <summary>
    ///     Multiplies what the projectile deals until it is fired again. Does nothing to what is not a projectile.
    /// </summary>
    public void Multiply(EntityUid projectileUid, float multiplier)
    {
        if (multiplier == 1f || !_projectileQuery.TryComp(projectileUid, out var projectileComponent))
            return;

        if (!_shotDamageQuery.HasComp(projectileUid))
            AddComp<KsShotDamageComponent>(projectileUid).UnmodifiedDamage = projectileComponent.Damage;

        // A new specifier: the one kept above stays as it is.
        projectileComponent.Damage *= multiplier;
    }
}
