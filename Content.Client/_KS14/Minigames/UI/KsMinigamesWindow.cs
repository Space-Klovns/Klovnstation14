using System.Numerics;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     The minigames window: the browser until the viewer is in a lobby, the lobby after. A refusal shows as a notice at the
///         top until the next state arrives. The browser has a fixed size its lists scroll in; the lobby is sized to its
///         contents. The window stays invisible until the first state has sized it, then is centred, so it never shows a
///         frame at the wrong size.
/// </summary>
public sealed partial class KsMinigamesWindow : FancyWindow
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly KsTguiNoticeBox _refusal = new() { NoticeColor = KsTguiNoticeColor.Danger, Visible = false };
    private readonly KsMinigameBrowserView _browser;
    private readonly KsMinigameLobbyView _lobby;
    private static readonly Vector2 BrowserSize = new(560f, 480f);
    private static readonly Vector2 BrowserMinSize = new(560f, 320f);
    private static readonly Vector2 LobbyMinSize = new(560f, 0f);

    private KsMinigamesEuiState? _state;
    private bool _revealPending;

    /// <summary>The player did something the server should hear about.</summary>
    public event Action<EuiMessageBase>? MessageRequested;

    /// <summary>Whether the lobby view, not the browser, is showing.</summary>
    public bool ShowingLobby => _lobby.Visible;

    public KsMinigameBrowserView BrowserView => _browser;
    public KsMinigameLobbyView LobbyView => _lobby;

    public KsMinigamesWindow()
    {
        IoCManager.InjectDependencies(this);

        Title = Loc.GetString("ks-tgui-minigames-title");
        SetSize = BrowserSize;
        MinSize = BrowserMinSize;
        Modulate = Color.Transparent;

        _browser = new KsMinigameBrowserView(_prototypes, Send, _timing);
        _lobby = new KsMinigameLobbyView(_prototypes, Format, Send, _timing);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
            Children = { _refusal, _browser, _lobby },
        };
        ContentsContainer.AddChild(root);
        _lobby.Visible = false;
    }

    public void SetState(KsMinigamesEuiState state)
    {
        var first = _state == null;
        _state = state;
        _refusal.Visible = false;

        var own = state.Own;
        if (first || _lobby.Visible != (own != null))
            FitTo(lobby: own != null);

        _revealPending |= first;
        _browser.Visible = own == null;
        _lobby.Visible = own != null;

        if (own != null)
            _lobby.SetState(state, own);
        else
            _browser.SetState(state, state.CannotCreate == null ? null : Format(state.CannotCreate));
    }

    /// <summary>Shows why the last action was refused. The dropdowns go back to what the server holds.</summary>
    public void ShowRefusal(KsPopupPayload reason)
    {
        if (_state is { } state)
            SetState(state);

        _refusal.Text = Format(reason);
        _refusal.Visible = true;
    }

    /// <summary>The browser gets its fixed size; the lobby none, so the window follows its contents.</summary>
    private void FitTo(bool lobby)
    {
        SetSize = lobby ? new Vector2(float.NaN, float.NaN) : BrowserSize;
        MinSize = lobby ? LobbyMinSize : BrowserMinSize;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!_revealPending)
            return;

        // Before this frame's layout and drawing: centre at the size the first state gave it, then show it.
        _revealPending = false;
        Measure(Vector2Helpers.Infinity);
        RecenterWindow(new Vector2(0.5f, 0.5f));
        Modulate = Color.White;
    }

    private void Send(EuiMessageBase message)
    {
        MessageRequested?.Invoke(message);
    }

    private string Format(KsPopupPayload payload)
    {
        return payload.Format(_entityManager);
    }
}
