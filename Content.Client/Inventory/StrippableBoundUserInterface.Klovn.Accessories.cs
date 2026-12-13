using Content.Shared._KS14.Accessories;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Localizations;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Inventory;

public sealed partial class StrippableBoundUserInterface
{
    [Dependency] private ContentLocalizationManager _ksLocalization = default!;

    /// <summary>
    ///     A button for each accessory on the owner's jumpsuit, and one to attach the one the user holds.
    /// </summary>
    private void KsAddAccessoryButtons()
    {
        var accessorySystem = EntMan.System<KsSharedAccessorySystem>();
        if (_strippingMenu == null || _player.LocalEntity is not { } localEntity || !accessorySystem.TryGetWornHolder(Owner, out var holder))
            return;

        foreach (var accessoryUid in accessorySystem.GetAccessories(holder.Value.AsNullable()))
        {
            var accessory = accessoryUid;
            var name = _ksLocalization.GetLocalizedEntityName(accessory, EntMan, Identity.Name(accessory, EntMan));
            var button = new Button { Text = Loc.GetString("ks-accessory-detach-verb", ("accessory", name)) };
            button.OnPressed += _ => SendPredictedMessage(new KsStripAccessoryButtonPressed(EntMan.GetNetEntity(accessory), attach: false));
            _strippingMenu.ButtonContainer.AddChild(button);
        }

        var held = EntMan.System<SharedHandsSystem>().GetActiveItem(localEntity);
        if (held is { } heldUid && EntMan.HasComponent<KsAccessoryComponent>(heldUid))
        {
            var name = _ksLocalization.GetLocalizedEntityName(heldUid, EntMan, Identity.Name(heldUid, EntMan));
            var button = new Button { Text = Loc.GetString("ks-accessory-attach-verb", ("accessory", name)) };
            button.OnPressed += _ => SendPredictedMessage(new KsStripAccessoryButtonPressed(EntMan.GetNetEntity(heldUid), attach: true));
            _strippingMenu.ButtonContainer.AddChild(button);
        }
    }
}
