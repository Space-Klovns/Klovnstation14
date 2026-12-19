using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared._KS14.Minigames;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>The window before the viewer is in a lobby: the types they can start and the lobbies they can join.</summary>
public sealed class KsMinigameBrowserView : BoxContainer
{
    /// <summary>The state column's width, whether or not a row shows an icon, so the columns before it never move.</summary>
    public const float StateIconWidth = 16f;

    private readonly IPrototypeManager _prototypes;
    private readonly Action<EuiMessageBase> _send;
    private readonly IGameTiming _timing;

    /// <summary>The create buttons, with what each waits on; a cooldown ends without the server saying so.</summary>
    private readonly List<CreateEntry> _createEntries = new();

    private readonly KsTguiSection _typesSection = new() { Title = Loc.GetString("ks-tgui-minigames-types-heading") };
    private readonly BoxContainer _typeButtons = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 4 };
    private readonly KsTguiSection _lobbiesSection = new()
    {
        Title = Loc.GetString("ks-tgui-minigames-lobbies-heading"),
        Fill = true,
        Scrollable = true,
        VerticalExpand = true,
    };
    private readonly BoxContainer _lobbyRows = new() { Orientation = LayoutOrientation.Vertical };

    /// <summary>The table holding the lobby rows, for layout tests.</summary>
    internal KsTguiTable? LobbyTable { get; private set; }

    public KsMinigameBrowserView(IPrototypeManager prototypes, Action<EuiMessageBase> send, IGameTiming timing)
    {
        _prototypes = prototypes;
        _send = send;
        _timing = timing;

        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = KsTguiSection.Gap;
        VerticalExpand = true;

        _typesSection.AddChild(_typeButtons);
        _lobbiesSection.AddChild(_lobbyRows);
        AddChild(_typesSection);
        AddChild(_lobbiesSection);
    }

    /// <param name="cannotCreate">Why the viewer cannot create a lobby, formatted, or null if they can.</param>
    public void SetState(KsMinigamesEuiState state, string? cannotCreate)
    {
        FillTypes(state, cannotCreate);
        FillLobbies(state);
    }

    private void FillTypes(KsMinigamesEuiState state, string? cannotCreate)
    {
        _typeButtons.RemoveAllChildren();
        _createEntries.Clear();

        foreach (var typeId in state.Types)
        {
            if (!_prototypes.TryIndex(typeId, out var type))
                continue;

            var typeCopy = typeId;
            var button = new KsTguiButton
            {
                Icon = KsMinigameIcons.Resolve(type.Icon),
                Text = Loc.GetString(type.Name),
                Fluid = true,
            };
            button.OnPressed += _ => _send(new KsMinigamesCreateMessage(typeCopy));
            _typeButtons.AddChild(button);

            var entry = new CreateEntry(button, type, cannotCreate, state.CreateBlocks.GetValueOrDefault(typeId));
            // The engine builds a plain tooltip once, on hover; this one is kept so the countdown ticks while it is open.
            button.TooltipSupplier = _ => entry.OpenTooltip = new Tooltip { Text = button.ToolTip };
            _createEntries.Add(entry);
            RefreshCreateButton(entry);
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        foreach (var entry in _createEntries)
        {
            if (entry.Block?.AvailableAt != null)
                RefreshCreateButton(entry);
        }
    }

    /// <summary>
    ///     Disables the button with the reason as its tooltip while the viewer cannot create, counting a cooldown down
    ///         against the client's own clock.
    /// </summary>
    private void RefreshCreateButton(CreateEntry entry)
    {
        var reason = entry.CannotCreate;
        var block = entry.Block;
        if (reason == null && block != null)
        {
            if (block.AvailableAt is { } availableAt && availableAt > _timing.CurTime)
            {
                var seconds = (int) Math.Ceiling((availableAt - _timing.CurTime).TotalSeconds);
                reason = Loc.GetString("ks-tgui-minigames-create-cooldown", ("seconds", seconds));
            }
            else if (block.Full)
            {
                reason = Loc.GetString("ks-tgui-minigames-create-full", ("max", entry.Type.MaxLobbies));
            }
        }

        entry.Button.Disabled = reason != null;
        var tooltip = reason ?? Loc.GetString(entry.Type.Description);
        if (entry.Button.ToolTip == tooltip)
            return;

        entry.Button.ToolTip = tooltip;
        if (entry.OpenTooltip is { Parent: not null } openTooltip)
            openTooltip.Text = tooltip;
    }

    private sealed record CreateEntry(KsTguiButton Button, KsMinigamePrototype Type, string? CannotCreate, KsMinigameCreateBlock? Block)
    {
        /// <summary>The tooltip last shown for <see cref="Button"/>; detached once it closes.</summary>
        public Tooltip? OpenTooltip;
    }

    private void FillLobbies(KsMinigamesEuiState state)
    {
        _lobbyRows.RemoveAllChildren();

        if (state.Lobbies.Count == 0)
        {
            _lobbyRows.AddChild(new KsTguiNoticeBox
            {
                Text = Loc.GetString("ks-tgui-minigames-no-lobbies"),
                NoticeColor = KsTguiNoticeColor.Info,
            });
            return;
        }

        var table = new KsTguiTable();
        table.AddChild(HeaderRow());
        foreach (var lobby in state.Lobbies)
        {
            table.AddChild(LobbyRow(lobby, state.IsAdmin));
        }

        LobbyTable = table;
        _lobbyRows.AddChild(table);
    }

    private static KsTguiTableRow HeaderRow()
    {
        var row = new KsTguiTableRow { Header = true };
        row.AddChild(new Label { Text = Loc.GetString("ks-tgui-minigames-column-type") });
        row.AddChild(new Label { Text = Loc.GetString("ks-tgui-minigames-column-host") });
        row.AddChild(new Label { Text = Loc.GetString("ks-tgui-minigames-column-settings"), HorizontalExpand = true });
        row.AddChild(new Label { Text = Loc.GetString("ks-tgui-minigames-column-players") });
        row.AddChild(new Control { MinWidth = StateIconWidth });
        row.AddChild(new Label { Text = string.Empty });
        return row;
    }

    private KsTguiTableRow LobbyRow(KsMinigameLobbyEntry lobby, bool isAdmin)
    {
        var typeName = _prototypes.TryIndex(lobby.Type, out var type) ? Loc.GetString(type.Name) : lobby.Type.Id;
        var summary = string.Join(", ", lobby.Summary.ConvertAll(id => Loc.GetString(id)));
        if (lobby.ModifierCount > 0)
        {
            var tag = Loc.GetString("ks-tgui-minigames-modifiers-tag", ("count", lobby.ModifierCount));
            summary = summary.Length == 0 ? tag : summary + ", " + tag;
        }

        var row = new KsTguiTableRow { Candystripe = true };
        row.AddChild(new Label { Text = typeName });
        row.AddChild(new Label { Text = lobby.HostName });
        row.AddChild(new Label { Text = summary, HorizontalExpand = true, ClipText = true });
        row.AddChild(new Label
        {
            Text = Loc.GetString("ks-tgui-minigames-player-count", ("count", lobby.MemberCount), ("max", KsMinigameText.MaxText(lobby.MaxPlayers))),
        });
        row.AddChild(StateIcon(lobby));
        row.AddChild(ActionCell(lobby, isAdmin));
        return row;
    }

    private static Control StateIcon(KsMinigameLobbyEntry lobby)
    {
        var cell = new Control { MinWidth = StateIconWidth };
        var inGame = lobby.Phase != KsMinigamePhase.Gathering;
        if (inGame || lobby.Locked)
        {
            cell.AddChild(new KsTguiIcon
            {
                Glyph = inGame ? KsTguiIcons.Play : KsTguiIcons.Lock,
                ToolTip = Loc.GetString(inGame ? "ks-tgui-minigames-state-in-game" : "ks-tgui-minigames-state-locked"),
                HorizontalAlignment = HAlignment.Center,
            });
        }

        return cell;
    }

    private Control ActionCell(KsMinigameLobbyEntry lobby, bool isAdmin)
    {
        var cell = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 4 };

        var join = new KsTguiButton
        {
            Text = Loc.GetString("ks-tgui-minigames-join"),
            Icon = KsTguiIcons.SignIn,
            Compact = true,
            Disabled = lobby.Locked || lobby.Phase != KsMinigamePhase.Gathering || lobby.MemberCount >= lobby.MaxPlayers,
            ToolTip = JoinTooltip(lobby),
        };
        var lobbyId = lobby.Id;
        join.OnPressed += _ => _send(new KsMinigamesJoinMessage(lobbyId));
        cell.AddChild(join);

        if (isAdmin)
        {
            var close = new KsTguiConfirmButton
            {
                Icon = KsTguiIcons.Trash,
                Compact = true,
                ConfirmText = Loc.GetString("ks-tgui-minigames-confirm"),
                ToolTip = Loc.GetString("ks-tgui-minigames-admin-close"),
            };
            close.Confirmed += () => _send(new KsMinigamesAdminCloseMessage(lobbyId));
            cell.AddChild(close);
        }

        return cell;
    }

    private static string? JoinTooltip(KsMinigameLobbyEntry lobby)
    {
        if (lobby.Phase != KsMinigamePhase.Gathering)
            return Loc.GetString("ks-tgui-minigames-state-in-game");
        if (lobby.Locked)
            return Loc.GetString("ks-tgui-minigames-state-locked");
        return lobby.MemberCount >= lobby.MaxPlayers ? Loc.GetString("ks-tgui-minigames-state-full") : null;
    }
}
