using Content.Shared._KS14.Weapons.Ranged.GunSwitching;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    [Dependency] private EntityQuery<GunSwitchingComponent> _ksGunSwitchingQuery = default!;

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
}
