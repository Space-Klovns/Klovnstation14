using Content.Shared._KS14.Accessories;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Inventory;

public sealed partial class StrippableBoundUserInterface
{
    /// <summary>
    ///     A button for each accessory on the owner's jumpsuit, and one to attach the one the user holds. That one
    ///     is always there: what the user holds changes without the window being rebuilt, so the server looks at
    ///     the hand when the button is pressed.
    /// </summary>
    private void KsAddAccessoryButtons()
    {
        var accessorySystem = EntMan.System<KsAccessorySystem>();
        if (_strippingMenu == null || !accessorySystem.TryGetWornHolder(Owner, out var holder))
            return;

        foreach (var accessoryUid in accessorySystem.GetAccessories(holder.AsNullable()))
        {
            var accessory = accessoryUid;
            var button = new Button { Text = Loc.GetString("ks-accessory-detach-verb", ("accessory", accessorySystem.GetAccessoryName(accessory))) };
            button.OnPressed += _ => SendPredictedMessage(new KsStripAccessoryButtonPressed(EntMan.GetNetEntity(accessory)));
            _strippingMenu.ButtonContainer.AddChild(button);
        }

        var attachButton = new Button { Text = Loc.GetString("ks-accessory-attach-held-button") };
        attachButton.OnPressed += _ => SendPredictedMessage(new KsStripAccessoryButtonPressed(null));
        _strippingMenu.ButtonContainer.AddChild(attachButton);
    }
}
