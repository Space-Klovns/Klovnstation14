using Robust.Client.Graphics;
using Content.Client._KS14.Tgui.Admin;
using Robust.Client.UserInterface.Controls;
using Content.Client.Administration.UI.CustomControls;

namespace Content.Client._KS14.Administration.AdminMenu.Bans;

/// <summary>
///     The Bans page's header row, in the columns of <see cref="KsAdminBanRow"/>.
/// </summary>
public sealed class KsAdminBansHeader : PanelContainer
{
    /// <summary>
    ///     The titles, which tests read to see none is cut.
    /// </summary>
    public readonly List<Label> Titles = new();

    public KsAdminBansHeader()
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            SeparationOverride = (int) KsAdminBanWidths.Separation,
        };
        AddChild(row);

        AddFixed(row, "ks-admin-menu-bans-id", KsAdminBanWidths.Id);
        AddText(row, "ks-admin-menu-bans-player", 3f);
        AddText(row, "ks-admin-menu-bans-reason", 5f);
        AddText(row, "ks-admin-menu-bans-admin", 2f);
        AddFixed(row, "ks-admin-menu-bans-banned", KsAdminBanWidths.Banned);
        AddFixed(row, "ks-admin-menu-bans-expires", KsAdminBanWidths.Expires);
        AddText(row, "ks-admin-menu-bans-pardoned", 2f);
        AddFixed(row, "ks-admin-menu-bans-round", KsAdminBanWidths.Round);
        AddFixed(row, "ks-admin-menu-bans-actions", KsAdminBanWidths.Actions);

        KsTguiTableRowLook.Attach(this, this, striped: false, header: true);
    }

    private void AddFixed(BoxContainer row, string titleId, float width)
    {
        if (row.ChildCount > 0)
            row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label { Text = Loc.GetString(titleId), SetWidth = width, ClipText = true };
        Titles.Add(label);
        row.AddChild(label);
    }

    private void AddText(BoxContainer row, string titleId, float ratio)
    {
        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label
        {
            Text = Loc.GetString(titleId),
            HorizontalExpand = true,
            SizeFlagsStretchRatio = ratio,
            ClipText = true,
        };
        Titles.Add(label);
        row.AddChild(label);
    }
}
