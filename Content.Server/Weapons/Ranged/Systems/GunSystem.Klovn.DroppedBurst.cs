using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    /// <summary>
    ///     A burst ends with whoever was firing it: a gun they drop or put away would fire the rest of it by itself.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBurstingGunParentChanged(Entity<GunComponent> gun, ref EntParentChangedMessage args)
    {
        // Damageable is what Update takes for a shooter. A gun that is its own shooter only changes grids.
        if (gun.Comp.BurstActivated && HasComp<DamageableComponent>(args.OldParent))
            KsInterruptShooting(gun);
    }
}
