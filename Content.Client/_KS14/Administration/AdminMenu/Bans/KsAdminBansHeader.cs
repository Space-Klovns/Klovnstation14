using Content.Client._KS14.Tgui.Admin;
using Robust.Client.UserInterface.Controls;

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
        var row = KsAdminMenuTable.AddRow(this, KsAdminBanWidths.Separation);

        AddFixed(row, "ks-admin-menu-bans-id", KsAdminBanWidths.Id);
        AddText(row, "ks-admin-menu-bans-player", KsAdminBanWidths.PlayerRatio);
        AddText(row, "ks-admin-menu-bans-reason", KsAdminBanWidths.ReasonRatio);
        AddText(row, "ks-admin-menu-bans-admin", KsAdminBanWidths.AdminRatio);
        AddFixed(row, "ks-admin-menu-bans-banned", KsAdminBanWidths.Banned);
        AddFixed(row, "ks-admin-menu-bans-expires", KsAdminBanWidths.Expires);
        AddText(row, "ks-admin-menu-bans-pardoned", KsAdminBanWidths.PardonedRatio);
        AddFixed(row, "ks-admin-menu-bans-round", KsAdminBanWidths.Round);
        AddFixed(row, "ks-admin-menu-bans-actions", KsAdminBanWidths.Actions);

        KsTguiTableRowLook.Attach(this, this, striped: false, header: true);
    }

    private void AddFixed(BoxContainer row, LocId titleId, float width)
    {
        Titles.Add(KsAdminMenuTable.AddFixed(row, Loc.GetString(titleId), width));
    }

    private void AddText(BoxContainer row, LocId titleId, float ratio)
    {
        Titles.Add(KsAdminMenuTable.AddText(row, Loc.GetString(titleId), ratio));
    }
}
