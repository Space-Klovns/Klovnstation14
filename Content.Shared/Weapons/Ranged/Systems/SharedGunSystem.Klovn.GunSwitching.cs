using Content.Shared._KS14.Weapons.Ranged.GunSwitching;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    [Dependency] protected EntityQuery<GunSwitchingComponent> _ksGunSwitchingQuery = default!;

    /// <returns>The gun selected by a <see cref="GunSwitchingComponent"/> that exists on the provided <paramref name="gunEntity"/>, if any. Otherwise, this is <paramref name="gunEntity"/>.</returns>
    public Entity<GunComponent> KsGetSwitchedGun(Entity<GunComponent> gunEntity)
    {
        if (_ksGunSwitchingQuery.TryGetComponent(gunEntity, out var gunSwitchingComponent) &&
            gunSwitchingComponent.SelectedUid is { } selectedUid &&
            _ksGunQuery.TryGetComponent(selectedUid, out var selectedGunComponent))
            return (selectedUid, selectedGunComponent);

        return gunEntity;
    }

    /// <inheritdoc cref="KsGetSwitchedGun(Entity{GunComponent})"/>
    public EntityUid KsGetSwitchedGunUid(EntityUid gunUid, bool requireGunComponent = true)
    {
        if (_ksGunSwitchingQuery.TryGetComponent(gunUid, out var gunSwitchingComponent) &&
            gunSwitchingComponent.SelectedUid is { } selectedUid &&
            (!requireGunComponent || _ksGunQuery.HasComponent(selectedUid)))
            return selectedUid;

        return gunUid;
    }

    /// <inheritdoc cref="KsGetSwitchedGun(Entity{GunComponent})"/>
    public Entity<GunComponent> KsGetSwitchedGun(EntityUid gunUid, GunComponent gunComponent)
        => KsGetSwitchedGun((gunUid, gunComponent));

    /// <summary>
    ///     Whether <paramref name="gunUid"/> has a round left to fire.
    /// </summary>
    /// <seealso cref="KsGetLiveAmmoCount"/>
    public bool KsHasLiveAmmo(EntityUid gunUid)
        => KsGetLiveAmmoCount(gunUid) > 0;

    /// <summary>
    ///     How many rounds <paramref name="gunUid"/> has left to fire. Unlike <see cref="GetAmmoCount"/>, it doesn't count
    ///         spent ones a gun keeps until they are ejected.
    /// </summary>
    public int KsGetLiveAmmoCount(EntityUid gunUid)
    {
        if (TryComp<RevolverAmmoProviderComponent>(gunUid, out var revolverComponent))
            return GetRevolverUnspentCount(revolverComponent);

        if (TryComp<BallisticAmmoProviderComponent>(gunUid, out var ballisticComponent))
        {
            var liveCount = ballisticComponent.UnspawnedCount;
            foreach (var roundUid in ballisticComponent.Entities)
            {
                if (!KsIsSpent(roundUid))
                    liveCount++;
            }

            return liveCount;
        }

        var count = GetAmmoCount(gunUid);
        if (HasComp<ChamberMagazineAmmoProviderComponent>(gunUid) && GetChamberEntity(gunUid) is { } chamberedUid && KsIsSpent(chamberedUid))
            count--;

        return count;
    }

    private bool KsIsSpent(EntityUid roundUid)
        => TryComp<CartridgeAmmoComponent>(roundUid, out var cartridgeComponent) && cartridgeComponent.Spent;
}
