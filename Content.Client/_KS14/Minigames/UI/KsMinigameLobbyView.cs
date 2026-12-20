using System.Linq;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     The window once the viewer is in a lobby: its header (who, how many, what state on one line, the host's lock and
///         start buttons), the host's settings, and the players with the viewer's own character previewed beside them.
///         Dropdowns outlive each state, so one the player has open stays open.
/// </summary>
public sealed class KsMinigameLobbyView : BoxContainer
{
    private const string Separator = " · ";

    private readonly IPrototypeManager _prototypes;
    private readonly Func<KsPopupPayload, string> _format;
    private readonly Action<EuiMessageBase> _send;
    private readonly IGameTiming _timing;

    private readonly KsTguiSection _header = new();
    private readonly BoxContainer _headerBody = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = KsTguiSection.Gap };
    private readonly KsTguiNoticeBox _countdownNotice = new() { NoticeColor = KsTguiNoticeColor.Info };
    private readonly KsTguiButton _readyButton = new();
    private readonly KsTguiButton _lockButton = new();
    private readonly KsTguiConfirmButton _leaveButton = new();
    private readonly KsTguiButton _startButton = new() { Icon = KsTguiIcons.Play, Color = KsTguiColor.Good };

    private readonly KsTguiSection _settings = new() { Title = Loc.GetString("ks-tgui-minigames-settings-heading") };
    private readonly BoxContainer _settingsBody = new() { Orientation = LayoutOrientation.Vertical };
    private readonly Dictionary<string, KsMinigameOptionPicker> _settingPickers = new();
    private string? _settingsSignature;
    private readonly KsMinigameModifiersSection _modifiers;
    private readonly KsMinigamePlayersSection _players;
    private readonly KsMinigameCharacterPreview _preview = new() { Visible = false };

    /// <summary>The players list grows to this tall, then scrolls: the window sizes to its content, and lobbies have no member cap.</summary>
    private const float PlayersMaxHeight = 360f;

    private bool _locked;
    private bool _ready;
    private TimeSpan? _startAt;
    private int _lastCountdownSeconds = int.MinValue;
    private (int Id, KsMinigamePhase Phase)? _lastPhase;

    public KsMinigameLobbyView(IPrototypeManager prototypes, Func<KsPopupPayload, string> format, Action<EuiMessageBase> send, IGameTiming timing)
    {
        _prototypes = prototypes;
        _format = format;
        _send = send;
        _timing = timing;

        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = KsTguiSection.Gap;
        VerticalExpand = true;

        _players = new KsMinigamePlayersSection(send);
        _modifiers = new KsMinigameModifiersSection(prototypes, send);
        BuildHeader();
        _settings.AddChild(_settingsBody);
        AddChild(_header);

        // Lobbies have no member cap, so the players scroll within the window instead of pushing it off screen.
        var playersScroll = new KsTguiScrollContainer { MaxHeight = PlayersMaxHeight, HScrollEnabled = false, HorizontalExpand = true, ReturnMeasure = true };
        playersScroll.AddChild(_players);
        AddChild(new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = KsTguiSection.Gap,
            Children = { playersScroll, _preview },
        });
        AddChild(_settings);
        AddChild(_modifiers);
    }

    public KsMinigameCharacterPreview Preview => _preview;

    public void SetState(KsMinigamesEuiState state, KsMinigameLobbyDetail lobby)
    {
        _startAt = lobby.StartAt;
        var isHost = lobby.You == lobby.Host;
        var gathering = lobby.Phase == KsMinigamePhase.Gathering;

        // A Leave armed before the game started would leave the match on the next click, not the lobby the player saw.
        if (_lastPhase != (lobby.Id, lobby.Phase))
            _leaveButton.Disarm();
        _lastPhase = (lobby.Id, lobby.Phase);

        _header.Title = Loc.GetString("ks-tgui-minigames-lobby-title", ("type", TypeName(lobby)), ("id", lobby.Id));
        UpdateButtons(lobby, isHost, gathering);
        FillHeader(lobby);
        FillSettings(lobby, isHost && gathering);
        _modifiers.SetState(lobby.Type, lobby.Modifiers, isHost && gathering);
        _players.SetState(lobby, state.IsAdmin);
        _preview.SetState(lobby, _prototypes.TryIndex(lobby.Type, out var type) ? type.CharacterCopy : new());
    }

    private void BuildHeader()
    {
        _readyButton.OnPressed += _ => _send(new KsMinigamesSetReadyMessage(!_ready));
        _lockButton.OnPressed += _ => _send(new KsMinigamesSetLockedMessage(!_locked));

        _leaveButton.Icon = KsTguiIcons.SignOut;
        _leaveButton.Text = Loc.GetString("ks-tgui-minigames-leave");
        _leaveButton.ConfirmText = Loc.GetString("ks-tgui-minigames-confirm");
        _leaveButton.Confirmed += () => _send(new KsMinigamesLeaveMessage());

        _startButton.Text = Loc.GetString("ks-tgui-minigames-start");
        _startButton.OnPressed += _ => _send(new KsMinigamesStartMessage());

        _header.Buttons = new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = 4,
            Children = { _readyButton, _lockButton, _leaveButton, _startButton },
        };
        _header.AddChild(_headerBody);
    }

    private void UpdateButtons(KsMinigameLobbyDetail lobby, bool isHost, bool gathering)
    {
        _locked = lobby.Locked;
        _ready = lobby.Members.FirstOrDefault(member => member.User == lobby.You)?.Ready ?? false;
        _readyButton.Visible = gathering;
        _readyButton.Selected = _ready;

        // The button states the current state; pressing it toggles.
        _readyButton.Text = Loc.GetString(_ready ? "ks-tgui-minigames-ready" : "ks-tgui-minigames-unready");
        _readyButton.Color = _ready ? KsTguiColor.Good : KsTguiColor.Default;
        _readyButton.Icon = _ready ? KsTguiIcons.Check : null;
        _readyButton.ToolTip = Loc.GetString("ks-tgui-minigames-ready-button-tooltip");

        _lockButton.Visible = isHost;
        _lockButton.Disabled = !gathering;
        _lockButton.Selected = lobby.Locked;
        _lockButton.Icon = lobby.Locked ? KsTguiIcons.Lock : KsTguiIcons.Unlock;
        _lockButton.Text = Loc.GetString(lobby.Locked ? "ks-tgui-minigames-unlock" : "ks-tgui-minigames-lock");

        var cannotStart = lobby.CannotStart == null ? null : _format(lobby.CannotStart);
        _startButton.Visible = isHost;
        _startButton.Disabled = !gathering || cannotStart != null || lobby.StartForced;

        // What pressing Start does: the game starts after the short countdown.
        _startButton.ToolTip = cannotStart ?? (gathering && _prototypes.TryIndex(lobby.Type, out var type)
            ? Loc.GetString("ks-tgui-minigames-start-tooltip", ("seconds", (int) type.ShortStartCountdown.TotalSeconds))
            : null);
    }

    private void FillHeader(KsMinigameLobbyDetail lobby)
    {
        _headerBody.RemoveAllChildren();

        if (lobby.Phase == KsMinigamePhase.Gathering && lobby.StartAt != null)
        {
            _lastCountdownSeconds = int.MinValue;
            _headerBody.AddChild(_countdownNotice);
            UpdateCountdownText();
        }

        if (lobby.Result != null)
            _headerBody.AddChild(Notice(_format(lobby.Result), KsTguiNoticeColor.Success));
        else if (lobby.Phase == KsMinigamePhase.InGame)
            _headerBody.AddChild(Notice(Loc.GetString("ks-tgui-minigames-notice-in-game"), KsTguiNoticeColor.Info));
        else if (lobby.Locked)
            _headerBody.AddChild(Notice(Loc.GetString("ks-tgui-minigames-notice-locked"), KsTguiNoticeColor.Warning));

        var host = lobby.Members.FirstOrDefault(member => member.User == lobby.Host)?.Name ?? string.Empty;
        var line = new BoxContainer { Orientation = LayoutOrientation.Horizontal };
        var hostCaption = Caption(Loc.GetString("ks-tgui-minigames-label-host"));
        hostCaption.Margin = new Thickness(0f, 0f, 4f, 0f);
        line.AddChild(hostCaption);
        line.AddChild(new Label { Text = host });
        AddPart(line, Loc.GetString("ks-tgui-minigames-header-players",
            ("count", lobby.Members.Count), ("min", lobby.MinPlayers), ("max", KsMinigameText.MaxText(lobby.MaxPlayers))));
        if (lobby.Phase == KsMinigamePhase.Gathering)
        {
            AddPart(line, Loc.GetString("ks-tgui-minigames-header-ready",
                ("ready", lobby.Members.Count(member => member.Ready)), ("count", lobby.Members.Count)));
        }
        AddPart(line, Loc.GetString(PhaseText(lobby.Phase)));
        if (lobby.Status != null)
            AddPart(line, _format(lobby.Status));

        _headerBody.AddChild(line);
    }

    /// <summary>A separator, then one part of the header's line.</summary>
    private static void AddPart(BoxContainer line, string text)
    {
        line.AddChild(Caption(Separator));
        line.AddChild(new Label { Text = text });
    }

    /// <summary>Label-coloured under tgui, by a class, so Baron keeps its own colour.</summary>
    private static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.AddStyleClass(KsTguiSheetlet.StyleClassLabelKey);
        return label;
    }

    /// <summary>
    ///     The host's settings, one labelled dropdown each. The list is rebuilt only when the settings themselves change:
    ///         moving a dropdown out of the tree closes it, so a state sent for anything else must leave them where they are.
    /// </summary>
    private void FillSettings(KsMinigameLobbyDetail lobby, bool enabled)
    {
        var options = lobby.Options.Where(state => state.Option.Scope == KsMinigameOptionScope.Host).ToList();
        _settings.Visible = options.Count > 0;

        var signature = string.Join('|', options.Select(state => $"{state.Option.Id}={state.Option.Label}"));
        if (signature != _settingsSignature)
        {
            _settingsSignature = signature;
            foreach (var picker in _settingPickers.Values)
            {
                picker.Orphan();
            }

            _settingPickers.Clear();
            _settingsBody.RemoveAllChildren();

            var list = new KsTguiLabeledList();
            foreach (var state in options)
            {
                list.AddItem(Loc.GetString(state.Option.Label)).XamlChildren.Add(SettingPicker(state.Option.Id));
            }

            _settingsBody.AddChild(list);
        }

        foreach (var state in options)
        {
            _settingPickers[state.Option.Id].Update(state.Option, state.Value, enabled);
        }
    }

    private KsMinigameOptionPicker SettingPicker(string optionId)
    {
        var picker = new KsMinigameOptionPicker(showDescription: true);
        picker.Picked += picked => _send(new KsMinigamesSetSettingMessage(optionId, picked));
        _settingPickers[optionId] = picker;
        return picker;
    }

    private string TypeName(KsMinigameLobbyDetail lobby)
    {
        return _prototypes.TryIndex(lobby.Type, out var type) ? Loc.GetString(type.Name) : lobby.Type.Id;
    }

    private static KsTguiNoticeBox Notice(string text, KsTguiNoticeColor color)
    {
        return new KsTguiNoticeBox { Text = text, NoticeColor = color };
    }

    private static string PhaseText(KsMinigamePhase phase)
    {
        return phase switch
        {
            KsMinigamePhase.Gathering => "ks-tgui-minigames-phase-gathering",
            KsMinigamePhase.InGame => "ks-tgui-minigames-phase-in-game",
            _ => "ks-tgui-minigames-phase-ending",
        };
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_startAt != null && _countdownNotice.Parent != null)
            UpdateCountdownText();
    }

    private int CountdownSeconds()
    {
        return _startAt is { } startAt
            ? Math.Max(0, (int) Math.Ceiling((startAt - _timing.CurTime).TotalSeconds))
            : 0;
    }

    /// <summary>Re-counts the countdown notice, only when the whole second changed so the layout is not redone every frame.</summary>
    private void UpdateCountdownText()
    {
        var seconds = CountdownSeconds();
        if (seconds == _lastCountdownSeconds)
            return;

        _lastCountdownSeconds = seconds;
        _countdownNotice.Text = Loc.GetString("ks-tgui-minigames-countdown", ("seconds", seconds));
    }
}
