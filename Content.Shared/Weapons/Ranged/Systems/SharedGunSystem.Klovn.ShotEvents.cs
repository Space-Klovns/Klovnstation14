using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared._KS14.Weapons.ShotDamage;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>
    ///     Tells the ammo, the gun and the shooter of a shot what it fired, once each.
    /// </summary>
    private void KsRaiseShotEvents(Entity<GunComponent> gun, List<(EntityUid? Entity, IShootable Shootable)> ammo, List<EntityUid> shotProjectiles, EntityUid? userUid)
    {
        if (shotProjectiles.Count > 0)
        {
            // Before anything below changes what this shot deals.
            var shotBeginsEv = new KsProjectileShotBeginsEvent();
            foreach (var projectileUid in shotProjectiles)
                RaiseLocalEvent(projectileUid, ref shotBeginsEv);

            var ammoUsedEv = new KsAmmoUsedEvent(shotProjectiles, userUid);
            foreach (var (firedAmmoUid, _) in ammo)
            {
                if (firedAmmoUid != null)
                    RaiseLocalEvent(firedAmmoUid.Value, ref ammoUsedEv);
            }

            // Once per shot, whatever it fired.
            var firedProjectilesEv = new KsGunFiredProjectilesEvent(shotProjectiles, userUid);
            RaiseLocalEvent(gun, ref firedProjectilesEv);
        }

        // The same once per shot on whoever fired, hitscan included, for abilities of the shooter rather than the gun.
        if (userUid is { } shooterUid)
        {
            var shooterFiredEv = new KsShooterFiredGunEvent(gun, shotProjectiles);
            RaiseLocalEvent(shooterUid, ref shooterFiredEv);
        }
    }
}
