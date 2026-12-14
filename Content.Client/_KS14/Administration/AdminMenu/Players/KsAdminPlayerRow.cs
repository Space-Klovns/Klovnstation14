using System.Globalization;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Admin;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Administration.Managers;
using Content.Client.Administration.UI.Tabs.PlayerTab;
using Content.Client.Administration.UI.CustomControls;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Administration;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Robust.Client.Console;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Administration.AdminMenu.Players;

/// <summary>
///     One player on the Players page: the stock columns, then what the server added (first seen, time connected, shared
///         connections, notes, bans, address) and the quick links. The columns are the header's, in the same widths.
/// </summary>
public sealed partial class KsAdminPlayerRow : PanelContainer
{
    [Dependency] private IClientAdminManager _adminManager = default!;
    [Dependency] private IClientConsoleHost _consoleHost = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    private readonly PlayerInfo _player;
    private readonly KsAdminMenuPlayerExtras? _extras;
    private readonly Label? _connectedLabel;
    private readonly TimeSpan _extrasReceivedAt;
    private readonly IGameTiming _gameTiming;
    private int _shownSeconds = -1;

    /// <summary>
    ///     The account name the row shows.
    /// </summary>
    public string PlayerName => _player.Username;

    public KsAdminPlayerRow(
        PlayerInfo player,
        KsAdminMenuPlayerExtras? extras,
        TimeSpan extrasReceivedAt,
        KsAdminPlayerColumns columns,
        StyleBoxFlat background,
        bool striped,
        AdminPlayerTabColorOption colorOption,
        AdminPlayerTabRoleTypeOption roleSetting,
        AdminPlayerTabSymbolOption symbolSetting)
    {
        IoCManager.InjectDependencies(this);
        _gameTiming = IoCManager.Resolve<IGameTiming>();
        _player = player;
        _extras = extras;
        _extrasReceivedAt = extrasReceivedAt;

        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            SeparationOverride = (int) KsAdminPlayerWidths.Separation,
        };
        AddChild(row);

        var username = AddText(row, player.Username, 2.8f, disabled: !player.Connected);
        var character = AddText(row, string.Empty, 2.8f);
        var job = AddText(row, player.StartingJob, 2f);
        var role = AddText(row, string.Empty, 2f);
        var playtime = AddText(row, player.PlaytimeString, 1.5f);
        FillRoleCells(player, character, role, colorOption, roleSetting, symbolSetting);

        // A narrow window elides these cells, so they show their whole text on hover.
        foreach (var cell in new[] { username, character, job, role, playtime })
        {
            if (cell.Text?.Length > 0)
            {
                cell.MouseFilter = MouseFilterMode.Pass;
                cell.ToolTip = cell.Text;
            }
        }

        AddFixedText(row, FormatFirstSeen(extras), KsAdminPlayerWidths.FirstSeen, tooltip: FirstSeenTooltip(extras));
        _connectedLabel = AddFixedText(row, string.Empty, KsAdminPlayerWidths.Connected);
        UpdateConnected();

        AddShared(row, extras);

        if ((columns & KsAdminPlayerColumns.Notes) != 0)
            AddNotes(row, extras);

        if ((columns & KsAdminPlayerColumns.Bans) != 0)
            AddBans(row, extras);

        if ((columns & KsAdminPlayerColumns.Address) != 0)
            AddFixedText(row, extras?.Address ?? Loc.GetString("ks-admin-menu-players-pending"), KsAdminPlayerWidths.Address);

        AddLinks(row);

        PanelOverride = background;
        KsTguiTableRowLook.Attach(this, this, striped, header: false);
    }

    private Label AddText(BoxContainer row, string text, float ratio, bool disabled = false)
    {
        if (row.ChildCount > 0)
            row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label
        {
            Text = text,
            HorizontalExpand = true,
            SizeFlagsStretchRatio = ratio,
            ClipText = true,
        };
        if (disabled)
            label.StyleClasses.Add("Disabled");

        row.AddChild(label);
        return label;
    }

    private Label AddFixedText(BoxContainer row, string text, float width, string? tooltip = null)
    {
        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var label = new Label
        {
            Text = text,
            SetWidth = width,
            ClipText = true,
        };
        if (tooltip != null)
        {
            label.MouseFilter = MouseFilterMode.Pass;
            label.ToolTip = tooltip;
        }

        row.AddChild(label);
        return label;
    }

    private void FillRoleCells(
        PlayerInfo player,
        Label character,
        Label role,
        AdminPlayerTabColorOption colorOption,
        AdminPlayerTabRoleTypeOption roleSetting,
        AdminPlayerTabSymbolOption symbolSetting)
    {
        var roles = _entityManager.System<SharedRoleSystem>();
        var rolePrototype = player.RoleProto == null ? null : _prototypeManager.Index(player.RoleProto.Value);

        var colorAntags = colorOption is AdminPlayerTabColorOption.Character or AdminPlayerTabColorOption.Both;
        var colorRoles = colorOption is AdminPlayerTabColorOption.Roletype or AdminPlayerTabColorOption.Both;
        if (colorOption is not (AdminPlayerTabColorOption.Off or AdminPlayerTabColorOption.Character or AdminPlayerTabColorOption.Roletype))
        {
            colorAntags = true;
            colorRoles = true;
        }

        var symbol = symbolSetting switch
        {
            AdminPlayerTabSymbolOption.Off => string.Empty,
            AdminPlayerTabSymbolOption.Basic => player.Antag ? Loc.GetString("player-tab-antag-prefix") : string.Empty,
            _ => player.Antag ? rolePrototype?.Symbol ?? RoleTypePrototype.FallbackSymbol : string.Empty,
        };

        character.Text = Loc.GetString("player-tab-character-name-antag-symbol", ("symbol", symbol), ("name", player.CharacterName));
        if (player.IdentityName != player.CharacterName)
            character.Text += $" [{player.IdentityName}]";

        if (player.Antag && colorAntags)
            character.FontColorOverride = rolePrototype?.Color ?? RoleTypePrototype.FallbackColor;

        var roleType = Loc.GetString(rolePrototype?.Name ?? RoleTypePrototype.FallbackName);
        var subtype = roles.GetRoleSubtypeLabel(rolePrototype?.Name ?? RoleTypePrototype.FallbackName, player.Subtype);
        role.Text = roleSetting switch
        {
            AdminPlayerTabRoleTypeOption.RoleTypeSubtype => roleType != subtype ? roleType + " - " + subtype : roleType,
            AdminPlayerTabRoleTypeOption.SubtypeRoleType => roleType != subtype ? subtype + " - " + roleType : roleType,
            AdminPlayerTabRoleTypeOption.RoleType => roleType,
            _ => subtype,
        };

        if (colorRoles)
            role.FontColorOverride = rolePrototype?.Color ?? RoleTypePrototype.FallbackColor;
    }

    private static string FormatFirstSeen(KsAdminMenuPlayerExtras? extras)
    {
        return extras?.FirstSeen is { } seen
            ? DateTime.SpecifyKind(seen, DateTimeKind.Utc).ToString("d", CultureInfo.CurrentCulture)
            : Loc.GetString("ks-admin-menu-players-pending");
    }

    private static string? FirstSeenTooltip(KsAdminMenuPlayerExtras? extras)
    {
        return extras?.FirstSeen is { } seen
            ? Loc.GetString("ks-admin-menu-players-first-seen-tooltip", ("time", DateTime.SpecifyKind(seen, DateTimeKind.Utc).ToString("g", CultureInfo.CurrentCulture)))
            : null;
    }

    /// <summary>
    ///     A span as the Connected column and its tooltip show it: the two largest units of days, hours and minutes.
    /// </summary>
    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
            span = TimeSpan.Zero;

        if (span.TotalDays >= 1)
            return Loc.GetString("ks-admin-menu-duration-days", ("days", (int) span.TotalDays), ("hours", span.Hours));

        if (span.TotalHours >= 1)
            return Loc.GetString("ks-admin-menu-duration-hours", ("hours", (int) span.TotalHours), ("minutes", span.Minutes));

        return Loc.GetString("ks-admin-menu-duration-minutes", ("minutes", (int) span.TotalMinutes));
    }

    private void UpdateConnected()
    {
        if (_connectedLabel == null)
            return;

        if (_extras == null)
        {
            _connectedLabel.Text = Loc.GetString("ks-admin-menu-players-pending");
            return;
        }

        if (_extras.ConnectedFor is not { } connected)
        {
            _connectedLabel.Text = Loc.GetString("ks-admin-menu-players-offline");
            return;
        }

        // The server sent a span, not a time, so the two clocks never meet: add the time since it arrived.
        var span = connected + (_gameTiming.RealTime - _extrasReceivedAt);
        _connectedLabel.Text = FormatDuration(span);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_extras?.ConnectedFor == null)
            return;

        var seconds = (int) (_gameTiming.RealTime - _extrasReceivedAt).TotalSeconds;
        if (seconds == _shownSeconds)
            return;

        _shownSeconds = seconds;
        UpdateConnected();
    }

    private void AddShared(BoxContainer row, KsAdminMenuPlayerExtras? extras)
    {
        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var icon = new KsTguiIcon
        {
            Glyph = KsTguiIcons.Link,
            MinWidth = KsAdminPlayerWidths.Shared,
            MaxWidth = KsAdminPlayerWidths.Shared,
            Align = Label.AlignMode.Center,
            Visible = true,
        };

        var shared = extras != null && extras.SharedAddressCount + extras.SharedHwidCount > 0;
        if (shared)
        {
            icon.IconColor = KsTguiPalettes.Average;
            icon.MouseFilter = MouseFilterMode.Pass;
            var tooltip = Loc.GetString("ks-admin-menu-players-shared-tooltip",
                ("address", extras!.SharedAddressCount),
                ("hwid", extras.SharedHwidCount));
            if (extras.SharedWith is { Count: > 0 } names)
                tooltip += "\n" + Loc.GetString("ks-admin-menu-players-shared-with", ("names", string.Join(", ", names)));

            icon.ToolTip = tooltip + "\n" + Loc.GetString("ks-admin-menu-players-shared-click");
            var userId = extras.UserId;
            icon.OnKeyBindDown += args =>
            {
                if (args.Function != EngineKeyFunctions.UIClick)
                    return;

                args.Handle();
                _entityManager.System<KsAdminMenuSystem>().RequestPlayerDetails(userId);
            };
        }
        else
        {
            // No link to speak of: the cell keeps its width and says nothing.
            icon.Glyph = null;
        }

        row.AddChild(icon);
    }

    private void AddNotes(BoxContainer row, KsAdminMenuPlayerExtras? extras)
    {
        var label = AddFixedText(row, string.Empty, KsAdminPlayerWidths.Notes);
        if (extras?.NotesCount is not { } notes)
        {
            label.Text = Loc.GetString("ks-admin-menu-players-pending");
            return;
        }

        var watchlists = extras.WatchlistCount ?? 0;
        var messages = extras.MessageCount ?? 0;
        label.Text = notes.ToString();
        label.MouseFilter = MouseFilterMode.Pass;
        label.ToolTip = Loc.GetString("ks-admin-menu-players-notes-tooltip", ("notes", notes), ("watchlists", watchlists), ("messages", messages));

        // A watched player is the one thing on this page an admin must not miss.
        if (watchlists > 0)
            label.FontColorOverride = KsTguiPalettes.Average;
    }

    private void AddBans(BoxContainer row, KsAdminMenuPlayerExtras? extras)
    {
        var label = AddFixedText(row, string.Empty, KsAdminPlayerWidths.Bans);
        if (extras?.ServerBanCount is not { } serverBans)
        {
            label.Text = Loc.GetString("ks-admin-menu-players-pending");
            return;
        }

        label.Text = serverBans.ToString();
        label.MouseFilter = MouseFilterMode.Pass;
        label.ToolTip = extras.LastBanId is { } lastId
            ? Loc.GetString("ks-admin-menu-players-bans-tooltip-last",
                ("servers", serverBans),
                ("roles", extras.RoleBanCount ?? 0),
                ("id", lastId),
                ("reason", extras.LastBanReason ?? string.Empty))
            : Loc.GetString("ks-admin-menu-players-bans-tooltip", ("servers", serverBans), ("roles", extras.RoleBanCount ?? 0));

        if (extras.HasActiveBan == true)
            label.FontColorOverride = KsTguiPalettes.Bad;
        else if (serverBans > 0)
            label.FontColorOverride = KsTguiPalettes.Average;
    }

    private void AddLinks(BoxContainer row)
    {
        row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });

        var links = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SetWidth = KsAdminPlayerWidths.Links,
        };
        row.AddChild(links);

        var guid = _player.SessionId.UserId.ToString();
        var entity = _player.NetEntity;

        if (_adminManager.CanCommand("follow"))
        {
            var ghost = _playerManager.LocalEntity is { } own && _entityManager.HasComponent<GhostComponent>(own);
            var reason = entity == null
                ? "ks-admin-menu-link-no-entity"
                : ghost ? null : "ks-admin-menu-link-orbit-needs-ghost";
            AddLink(links, KsTguiIcons.Ghost, "ks-admin-menu-link-orbit", reason, () => _consoleHost.ExecuteCommand($"follow {entity}"));
        }

        if (_adminManager.CanCommand("tpto"))
        {
            AddLink(links, KsTguiIcons.LocationArrow, "ks-admin-menu-link-jump", entity == null ? "ks-admin-menu-link-no-entity" : null,
                () => _consoleHost.ExecuteCommand($"tpto {entity}"));
        }

        if (_adminManager.CanCommand("playerpanel"))
            AddLink(links, KsTguiIcons.IdCard, "ks-admin-menu-link-panel", null, () => _consoleHost.ExecuteCommand($"playerpanel {guid}"));

        if (_adminManager.CanCommand("adminlogs"))
        {
            AddLink(links, KsTguiIcons.FileLines, "ks-admin-menu-link-logs", null, () =>
            {
                if (_entityManager.TrySystem<KsAdminMenuSystem>(out var system))
                    system.RequestOpenPlayerLogs(_player.SessionId);
            });
        }

        if (_adminManager.CanCommand("adminnotes"))
            AddLink(links, KsTguiIcons.NoteSticky, "ks-admin-menu-link-notes", null, () => _consoleHost.ExecuteCommand($"adminnotes {guid}"));

        if (_adminManager.CanCommand("banlist"))
            AddLink(links, KsTguiIcons.Gavel, "ks-admin-menu-link-bans", null, ShowBans);
    }

    /// <summary>
    ///     Switches the menu to the Bans page, filtered to this player. Outside a menu, as in a test, it opens the ban list window.
    /// </summary>
    private void ShowBans()
    {
        for (var parent = Parent; parent != null; parent = parent.Parent)
        {
            if (parent is KsAdminMenuWindow window)
            {
                window.ShowBansOf(_player.SessionId, _player.Username);
                return;
            }
        }

        _consoleHost.ExecuteCommand($"banlist {_player.SessionId.UserId}");
    }

    /// <summary>
    ///     An icon-only link, which always says what it does and, when unavailable, why.
    /// </summary>
    private static void AddLink(BoxContainer links, string icon, string nameId, string? disabledReasonId, Action pressed)
    {
        var button = new KsTguiButton
        {
            Icon = icon,
            Compact = true,
            Disabled = disabledReasonId != null,
            ToolTip = disabledReasonId == null
                ? Loc.GetString(nameId)
                : Loc.GetString("ks-admin-menu-link-unavailable", ("link", Loc.GetString(nameId)), ("reason", Loc.GetString(disabledReasonId))),
        };
        button.OnPressed += _ => pressed();
        links.AddChild(button);
    }
}
