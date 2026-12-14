using Robust.Client.Graphics;
using Content.Client._KS14.Tgui.Admin;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Administration.UI.CustomControls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace Content.Client._KS14.Administration.AdminMenu.Players;

/// <summary>
///     The Players page's header row. Clicking a title sorts by it, as the stock header does.
/// </summary>
public sealed class KsAdminPlayersHeader : PanelContainer
{
    private readonly Dictionary<KsAdminPlayersColumn, Label> _labels = new();

    public event Action<KsAdminPlayersColumn>? OnHeaderClicked;

    public KsAdminPlayersHeader(KsAdminPlayerColumns columns)
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            SeparationOverride = (int) KsAdminPlayerWidths.Separation,
        };
        AddChild(row);

        AddText(row, KsAdminPlayersColumn.Username, 2.8f);
        AddText(row, KsAdminPlayersColumn.Character, 2.8f);
        AddText(row, KsAdminPlayersColumn.Job, 2f);
        AddText(row, KsAdminPlayersColumn.RoleType, 2f);
        AddText(row, KsAdminPlayersColumn.Playtime, 1.5f, tooltip: Loc.GetString("player-tab-entry-tooltip"));
        AddFixed(row, KsAdminPlayersColumn.FirstSeen, KsAdminPlayerWidths.FirstSeen);
        AddFixed(row, KsAdminPlayersColumn.Connected, KsAdminPlayerWidths.Connected);

        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });
        row.AddChild(new KsTguiIcon
        {
            Glyph = KsTguiIcons.Link,
            MinWidth = KsAdminPlayerWidths.Shared,
            MaxWidth = KsAdminPlayerWidths.Shared,
            Align = Label.AlignMode.Center,
            MouseFilter = MouseFilterMode.Pass,
            ToolTip = Loc.GetString("ks-admin-menu-players-shared-header-tooltip"),
        });

        if ((columns & KsAdminPlayerColumns.Notes) != 0)
            AddFixed(row, KsAdminPlayersColumn.Notes, KsAdminPlayerWidths.Notes);

        if ((columns & KsAdminPlayerColumns.Bans) != 0)
            AddFixed(row, KsAdminPlayersColumn.Bans, KsAdminPlayerWidths.Bans);

        if ((columns & KsAdminPlayerColumns.Address) != 0)
            AddFixed(row, KsAdminPlayersColumn.Address, KsAdminPlayerWidths.Address);

        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });
        row.AddChild(new Label
        {
            Text = Loc.GetString("ks-admin-menu-players-links"),
            SetWidth = KsAdminPlayerWidths.Links,
            ClipText = true,
        });

        ResetText();
        KsTguiTableRowLook.Attach(this, this, striped: false, header: true);
    }

    private void AddText(BoxContainer row, KsAdminPlayersColumn column, float ratio, string? tooltip = null)
    {
        if (row.ChildCount > 0)
            row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label
        {
            HorizontalExpand = true,
            SizeFlagsStretchRatio = ratio,
            ClipText = true,
            MouseFilter = MouseFilterMode.Pass,
            ToolTip = tooltip,
        };
        label.OnKeyBindDown += args => Clicked(args, column);
        _labels[column] = label;
        row.AddChild(label);
    }

    private void AddFixed(BoxContainer row, KsAdminPlayersColumn column, float width)
    {
        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label
        {
            SetWidth = width,
            ClipText = true,
            MouseFilter = MouseFilterMode.Pass,
        };
        label.OnKeyBindDown += args => Clicked(args, column);
        _labels[column] = label;
        row.AddChild(label);
    }

    public Label GetHeader(KsAdminPlayersColumn column) => _labels[column];

    public void ResetText()
    {
        foreach (var (column, label) in _labels)
            label.Text = Loc.GetString(TitleId(column));
    }

    private static string TitleId(KsAdminPlayersColumn column)
    {
        return column switch
        {
            KsAdminPlayersColumn.Username => "player-tab-username",
            KsAdminPlayersColumn.Character => "player-tab-character",
            KsAdminPlayersColumn.Job => "player-tab-job",
            KsAdminPlayersColumn.RoleType => "player-tab-roletype",
            KsAdminPlayersColumn.Playtime => "player-tab-playtime",
            KsAdminPlayersColumn.FirstSeen => "ks-admin-menu-players-first-seen",
            KsAdminPlayersColumn.Connected => "ks-admin-menu-players-connected",
            KsAdminPlayersColumn.Notes => "ks-admin-menu-players-notes",
            KsAdminPlayersColumn.Bans => "ks-admin-menu-players-bans",
            KsAdminPlayersColumn.Address => "ks-admin-menu-players-address",
            _ => throw new ArgumentOutOfRangeException(nameof(column), column, null),
        };
    }

    private void Clicked(GUIBoundKeyEventArgs args, KsAdminPlayersColumn column)
    {
        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        OnHeaderClicked?.Invoke(column);
        args.Handle();
    }
}

/// <summary>
///     The columns the Players page sorts by.
/// </summary>
public enum KsAdminPlayersColumn : byte
{
    Username,
    Character,
    Job,
    RoleType,
    Playtime,
    FirstSeen,
    Connected,
    Notes,
    Bans,
    Address,
}
