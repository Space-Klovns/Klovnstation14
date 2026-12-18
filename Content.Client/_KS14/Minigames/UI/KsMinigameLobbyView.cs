using System.Linq;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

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

    private readonly KsTguiSection _header = new();
    private readonly BoxContainer _headerBody = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = KsTguiSection.Gap };
    private readonly KsTguiButton _lockButton = new();
    private readonly KsTguiConfirmButton _leaveButton = new();
    private readonly KsTguiButton _startButton = new() { Icon = KsTguiIcons.Play, Color = KsTguiColor.Good };

    private readonly KsTguiSection _settings = new() { Title = Loc.GetString("ks-tgui-minigames-settings-heading") };
    private readonly BoxContainer _settingsBody = new() { Orientation = LayoutOrientation.Vertical };
    private readonly Dictionary<string, KsMinigameOptionPicker> _settingPickers = new();
    private readonly KsMinigamePlayersSection _players;
    private readonly KsMinigameCharacterPreview _preview = new() { Visible = false };

    private bool _locked;

    public KsMinigameLobbyView(IPrototypeManager prototypes, Func<KsPopupPayload, string> format, Action<EuiMessageBase> send)
    {
        _prototypes = prototypes;
        _format = format;
        _send = send;

        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = KsTguiSection.Gap;
        VerticalExpand = true;

        _players = new KsMinigamePlayersSection(send);
        BuildHeader();
        _settings.AddChild(_settingsBody);
        AddChild(_header);
        AddChild(_settings);
        AddChild(new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = KsTguiSection.Gap,
            Children = { _players, _preview },
        });
    }

    public KsMinigameCharacterPreview Preview => _preview;

    public void SetState(KsMinigamesEuiState state, KsMinigameLobbyDetail lobby)
    {
        var isHost = lobby.You == lobby.Host;
        var gathering = lobby.Phase == KsMinigamePhase.Gathering;

        _header.Title = Loc.GetString("ks-tgui-minigames-lobby-title", ("type", TypeName(lobby)), ("id", lobby.Id));
        UpdateButtons(lobby, isHost, gathering);
        FillHeader(lobby);
        FillSettings(lobby, isHost && gathering);
        _players.SetState(lobby, state.IsAdmin);
        _preview.SetState(lobby, _prototypes.TryIndex(lobby.Type, out var type) ? type.CharacterCopy : new());
    }

    private void BuildHeader()
    {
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
            Children = { _lockButton, _leaveButton, _startButton },
        };
        _header.AddChild(_headerBody);
    }

    private void UpdateButtons(KsMinigameLobbyDetail lobby, bool isHost, bool gathering)
    {
        _locked = lobby.Locked;
        _lockButton.Visible = isHost;
        _lockButton.Disabled = !gathering;
        _lockButton.Selected = lobby.Locked;
        _lockButton.Icon = lobby.Locked ? KsTguiIcons.Lock : KsTguiIcons.Unlock;
        _lockButton.Text = Loc.GetString(lobby.Locked ? "ks-tgui-minigames-unlock" : "ks-tgui-minigames-lock");

        var cannotStart = lobby.CannotStart == null ? null : _format(lobby.CannotStart);
        _startButton.Visible = isHost;
        _startButton.Disabled = !gathering || cannotStart != null;
        _startButton.ToolTip = cannotStart;
    }

    private void FillHeader(KsMinigameLobbyDetail lobby)
    {
        _headerBody.RemoveAllChildren();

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
            ("count", lobby.Members.Count), ("min", lobby.MinPlayers), ("max", lobby.MaxPlayers)));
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

    private void FillSettings(KsMinigameLobbyDetail lobby, bool enabled)
    {
        foreach (var picker in _settingPickers.Values)
        {
            picker.Orphan();
        }

        _settingsBody.RemoveAllChildren();
        var options = lobby.Options.Where(state => state.Option.Scope == KsMinigameOptionScope.Host).ToList();
        _settings.Visible = options.Count > 0;
        _settingPickers.Keys.Where(id => options.All(state => state.Option.Id != id)).ToList().ForEach(id => _settingPickers.Remove(id));

        var list = new KsTguiLabeledList();
        foreach (var state in options)
        {
            list.AddItem(Loc.GetString(state.Option.Label)).XamlChildren.Add(SettingPicker(state, enabled));
        }

        _settingsBody.AddChild(list);
    }

    private KsMinigameOptionPicker SettingPicker(KsMinigameOptionState state, bool enabled)
    {
        if (!_settingPickers.TryGetValue(state.Option.Id, out var picker))
        {
            picker = new KsMinigameOptionPicker(showDescription: true);
            var optionId = state.Option.Id;
            picker.Picked += picked => _send(new KsMinigamesSetSettingMessage(optionId, picked));
            _settingPickers[optionId] = picker;
        }

        picker.Update(state.Option, state.Value, enabled);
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
}
