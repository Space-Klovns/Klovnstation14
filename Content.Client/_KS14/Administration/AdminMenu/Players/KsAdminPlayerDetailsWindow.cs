using Content.Shared._KS14.Administration.AdminMenu;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._KS14.Administration.AdminMenu.Players;

/// <summary>
///     Who else ever connected from the same address or hardware id as one player, from the whole connection history.
/// </summary>
public sealed class KsAdminPlayerDetailsWindow : DefaultWindow
{
    public KsAdminPlayerDetailsWindow(string playerName, KsAdminMenuPlayerDetailsEvent details)
    {
        Title = Loc.GetString("ks-admin-menu-players-details-title", ("player", playerName));
        MinWidth = 320;

        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(8) };
        AddSection(box, "ks-admin-menu-players-details-address", details.AddressCount, details.AddressNames);
        AddSection(box, "ks-admin-menu-players-details-hwid", details.HwidCount, details.HwidNames);
        ContentsContainer.AddChild(box);
    }

    private static void AddSection(BoxContainer box, string locId, int count, List<string>? names)
    {
        box.AddChild(new Label { Text = Loc.GetString(locId, ("count", count)) });
        if (names == null)
            return;

        foreach (var name in names)
        {
            box.AddChild(new Label { Text = name, Margin = new Thickness(12, 0, 0, 0) });
        }

        if (names.Count < count)
            box.AddChild(new Label { Text = Loc.GetString("ks-admin-menu-players-details-more", ("count", count - names.Count)), Margin = new Thickness(12, 0, 0, 0) });
    }
}
