using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

public sealed partial class GunSwitchingSystem
{
    [Dependency] private INetConfigurationManager _netConfigurationManager = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    /// <summary>
    ///     Moves on from a gun that ran dry. On letting go rather than on the last shot: with the button still down, the
    ///         next shot request would find a full-auto main gun and fire it.
    /// </summary>
    /// <seealso cref="KsCCVars.GunAutoSwitchWhenEmpty"/>
    [SubscribeLocalEvent]
    private void OnKsGunTriggerReleased(Entity<ActiveGunSwitchingTargetComponent> entity, ref KsGunTriggerReleasedEvent args)
    {
        if (!_netConfigurationManager.GetClientCVar(args.Session.Channel, KsCCVars.GunAutoSwitchWhenEmpty) ||
            _gunSystem.KsHasLiveAmmo(entity) ||
            !_containerSystem.TryGetContainingContainer(entity.Owner, out var container) ||
            !TryComp<GunSwitchingComponent>(container.Owner, out var gunSwitchingComponent) ||
            gunSwitchingComponent.SelectedUid != entity.Owner)
            return;

        var parentEntity = (Entity<GunSwitchingComponent>)(container.Owner, gunSwitchingComponent);
        if (!TryGetNextOption(parentEntity, out var option, requireAmmo: true))
            return;

        SelectOption(parentEntity, option, args.PlayerUid);
        _popupSystem.PopupEntity(
            KsPopupMessage.Create("ks-gunswitching-auto-switched", ("gun", option.GunUid ?? parentEntity.Owner)),
            parentEntity,
            args.PlayerUid);
    }
}
