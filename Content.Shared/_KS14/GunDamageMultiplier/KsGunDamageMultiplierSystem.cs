using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared._KS14.Weapons.ShotDamage;

namespace Content.Shared._KS14.GunDamageMultiplier;

public sealed partial class KsGunDamageMultiplierSystem : EntitySystem
{
    [Dependency] private KsShotDamageSystem _shotDamageSystem = default!;

    // Not GunShotEvent: its ammo is the cartridges, and the bullets they spawn are separate entities.
    [SubscribeLocalEvent]
    private void OnFiredProjectiles(Entity<KsGunDamageMultiplierComponent> entity, ref KsGunFiredProjectilesEvent args)
    {
        foreach (var projectileUid in args.ProjectileUids)
            _shotDamageSystem.Multiply(projectileUid, entity.Comp.Multiplier);
    }
}
