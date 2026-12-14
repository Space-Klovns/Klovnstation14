using System.Linq;
using System.Globalization;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Admin;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Administration.Managers;
using Content.Client.Administration.UI.CustomControls;
using Content.Shared._KS14.Administration.AdminMenu;
using Robust.Client.Console;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Administration.AdminMenu.Bans;

/// <summary>
///     One ban on the Bans page: the columns of <see cref="KsAdminBansHeader"/> and the row's actions. A pardon is a
///         <see cref="KsTguiConfirmButton"/>, so it takes two presses, and is only offered on a ban still in force.
/// </summary>
public sealed partial class KsAdminBanRow : PanelContainer
{
    [Dependency] private IClientAdminManager _adminManager = default!;
    [Dependency] private IClientConsoleHost _consoleHost = default!;

    public KsAdminMenuBanEntry Entry { get; }

    /// <summary>
    ///     Whether the ban is neither pardoned nor expired, as of when the row was made.
    /// </summary>
    public bool Active { get; }

    /// <summary>
    ///     The pardon button, null when the ban is not in force or the admin may not pardon.
    /// </summary>
    public KsTguiConfirmButton? PardonButton { get; }

    /// <summary>
    ///     The labels that hold text, which tests read to see none is cut.
    /// </summary>
    public readonly List<Label> Cells = new();

    /// <summary>
    ///     Raised to show the whole reason, and to show the ids; the second carries the screen position for the popup.
    /// </summary>
    public event Action<KsAdminMenuBanEntry>? ReasonRequested;
    public event Action<KsAdminMenuBanEntry>? IdsRequested;

    /// <summary>
    ///     Raised with the ban's id once the pardon was confirmed. The page sends it; the server answers with the new list.
    /// </summary>
    public event Action<int>? PardonConfirmed;

    public KsAdminBanRow(KsAdminMenuBanEntry entry, bool striped, StyleBoxFlat background)
    {
        IoCManager.InjectDependencies(this);
        Entry = entry;
        var ban = entry.Ban;
        Active = ban.Unban == null && (ban.ExpirationTime == null || ban.ExpirationTime > DateTime.UtcNow);

        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            SeparationOverride = (int) KsAdminBanWidths.Separation,
        };
        AddChild(row);

        AddFixed(row, ban.Id?.ToString() ?? string.Empty, KsAdminBanWidths.Id);
        var players = AddText(row, PlayerText(entry), 3f);
        players.ToolTip = string.Join('\n', ban.UserIds.Select((id, index) => $"{NameAt(entry, index) ?? "?"} ({id})"));
        players.MouseFilter = Control.MouseFilterMode.Pass;

        var reason = AddText(row, FirstLine(ban.Reason), 5f);
        reason.ToolTip = reason.Text + "\n" + Loc.GetString("ks-admin-menu-bans-reason-click");
        reason.MouseFilter = Control.MouseFilterMode.Pass;
        reason.OnKeyBindDown += args =>
        {
            if (args.Function != Robust.Shared.Input.EngineKeyFunctions.UIClick)
                return;

            args.Handle();
            ReasonRequested?.Invoke(entry);
        };

        var admin = AddText(row, ban.BanningAdminName ?? Loc.GetString("ks-admin-menu-bans-no-admin"), 2f);
        admin.ToolTip = admin.Text;
        admin.MouseFilter = Control.MouseFilterMode.Pass;

        var banned = AddFixed(row, FormatDate(ban.BanTime), KsAdminBanWidths.Banned);
        banned.ToolTip = FormatTooltip(ban.BanTime);
        banned.MouseFilter = Control.MouseFilterMode.Pass;

        var expires = AddFixed(row,
            ban.ExpirationTime is { } expiry ? FormatDate(expiry) : Loc.GetString("ks-admin-menu-bans-permanent"),
            KsAdminBanWidths.Expires);
        if (ban.ExpirationTime is { } expiryTime)
        {
            expires.ToolTip = FormatTooltip(expiryTime);
            expires.MouseFilter = Control.MouseFilterMode.Pass;
        }

        if (Active)
            expires.FontColorOverride = KsTguiPalettes.Bad;

        var pardoned = AddText(row, string.Empty, 2f);
        if (ban.Unban is { } unban)
        {
            pardoned.Text = Loc.GetString("ks-admin-menu-bans-pardoned-by",
                ("admin", unban.UnbanningAdmin ?? Loc.GetString("ks-admin-menu-bans-no-admin")));
            pardoned.ToolTip = pardoned.Text + "\n" + FormatTooltip(unban.UnbanTime);
            pardoned.MouseFilter = Control.MouseFilterMode.Pass;
            pardoned.FontColorOverride = KsTguiPalettes.Good;
        }

        AddFixed(row, entry.RoundId?.ToString() ?? string.Empty, KsAdminBanWidths.Round);

        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });
        var actions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SetWidth = KsAdminBanWidths.Actions };
        row.AddChild(actions);

        AddAction(actions, KsTguiIcons.Eye, "ks-admin-menu-bans-action-reason", () => ReasonRequested?.Invoke(entry));
        AddAction(actions, KsTguiIcons.IdCard, "ks-admin-menu-bans-action-ids", () => IdsRequested?.Invoke(entry));

        if (ban.UserIds.Length > 0)
        {
            var guid = ban.UserIds[0].UserId;
            if (_adminManager.CanCommand("playerpanel"))
                AddAction(actions, KsTguiIcons.User, "ks-admin-menu-bans-action-panel", () => _consoleHost.ExecuteCommand($"playerpanel {guid}"));

            if (_adminManager.CanCommand("banlist"))
                AddAction(actions, KsTguiIcons.Gavel, "ks-admin-menu-bans-action-list", () => _consoleHost.ExecuteCommand($"banlist {guid}"));
        }

        if (Active && ban.Id is { } id && _adminManager.CanCommand("pardon"))
        {
            PardonButton = new KsTguiConfirmButton
            {
                Icon = KsTguiIcons.Trash,
                Color = KsTguiColor.Bad,
                Compact = true,
                ConfirmText = Loc.GetString("ks-admin-menu-bans-pardon-confirm"),
                ToolTip = Loc.GetString("ks-admin-menu-bans-action-pardon"),
            };
            PardonButton.Confirmed += () => PardonConfirmed?.Invoke(id);
            actions.AddChild(PardonButton);
        }

        PanelOverride = background;
        KsTguiTableRowLook.Attach(this, this, striped, header: false);
    }

    private static string? NameAt(KsAdminMenuBanEntry entry, int index) => index < entry.PlayerNames.Count ? entry.PlayerNames[index] : null;

    private static string PlayerText(KsAdminMenuBanEntry entry)
    {
        if (entry.Ban.UserIds.Length == 0)
            return Loc.GetString("ks-admin-menu-bans-no-player");

        return string.Join(", ", entry.Ban.UserIds.Select((id, index) => NameAt(entry, index) ?? id.ToString()));
    }

    private static string FirstLine(string reason)
    {
        var end = reason.IndexOfAny(['\r', '\n']);
        return end < 0 ? reason : reason[..end];
    }

    public static string FormatDate(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("d", CultureInfo.CurrentCulture);

    public static string FormatTooltip(DateTime utc)
    {
        return Loc.GetString("ks-admin-menu-bans-time-tooltip", ("time", DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("g", CultureInfo.CurrentCulture)));
    }

    private Label AddFixed(BoxContainer row, string text, float width)
    {
        if (row.ChildCount > 0)
            row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label { Text = text, SetWidth = width, ClipText = true };
        Cells.Add(label);
        row.AddChild(label);
        return label;
    }

    private Label AddText(BoxContainer row, string text, float ratio)
    {
        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label
        {
            Text = text,
            HorizontalExpand = true,
            SizeFlagsStretchRatio = ratio,
            ClipText = true,
        };
        Cells.Add(label);
        row.AddChild(label);
        return label;
    }

    private static void AddAction(BoxContainer actions, string icon, string tooltipId, Action pressed)
    {
        var button = new KsTguiButton { Icon = icon, Compact = true, ToolTip = Loc.GetString(tooltipId) };
        button.OnPressed += _ => pressed();
        actions.AddChild(button);
    }
}
