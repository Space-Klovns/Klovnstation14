using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.Administration.AdminMenu;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Administration.AdminMenu.Players;

/// <summary>
///     Who else ever connected from the same address or hardware id as one player, from the whole connection history. One
///         window, owned by the Players page and shown again with each answer.
/// </summary>
public sealed class KsAdminPlayerDetailsWindow : FancyWindow
{
    private readonly KsTguiSection _addressSection;
    private readonly KsTguiSection _hwidSection;

    public KsAdminPlayerDetailsWindow()
    {
        MinWidth = 320;

        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(6),
            SeparationOverride = 6,
        };
        _addressSection = new KsTguiSection();
        _hwidSection = new KsTguiSection();
        box.AddChild(_addressSection);
        box.AddChild(_hwidSection);
        ContentsContainer.AddChild(box);
    }

    /// <summary>
    ///     Shows an answer, replacing the one shown before.
    /// </summary>
    public void Update(string playerName, KsAdminMenuPlayerDetailsEvent details)
    {
        Title = Loc.GetString("ks-admin-menu-players-details-title", ("player", playerName));
        FillSection(_addressSection, "ks-admin-menu-players-details-address", details.AddressCount, details.AddressNames);
        FillSection(_hwidSection, "ks-admin-menu-players-details-hwid", details.HwidCount, details.HwidNames);
    }

    private static void FillSection(KsTguiSection section, LocId titleId, int count, List<string>? names)
    {
        section.ClearBody();
        section.Title = Loc.GetString(titleId, ("count", count));
        if (names == null)
            return;

        foreach (var name in names)
        {
            section.AddChild(new Label { Text = name });
        }

        if (names.Count < count)
            section.AddChild(new Label { Text = Loc.GetString("ks-admin-menu-players-details-more", ("count", count - names.Count)) });
    }
}
