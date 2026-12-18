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

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     The minigames window: the browser until the viewer is in a lobby, the lobby after. A refusal shows as a notice at the
///         top until the next state arrives.
/// </summary>
public sealed partial class KsMinigamesWindow : FancyWindow
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private readonly KsTguiNoticeBox _refusal = new() { NoticeColor = KsTguiNoticeColor.Danger, Visible = false };
    private readonly KsMinigameBrowserView _browser;
    private readonly KsMinigameLobbyView _lobby;
    private KsMinigamesEuiState? _state;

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
        SetSize = new Vector2(560f, 480f);
        MinSize = new Vector2(560f, 320f);

        _browser = new KsMinigameBrowserView(_prototypes, Send);
        _lobby = new KsMinigameLobbyView(_prototypes, Format, Send);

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
        _state = state;
        _refusal.Visible = false;

        var own = state.Own;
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

    private void Send(EuiMessageBase message)
    {
        MessageRequested?.Invoke(message);
    }

    private string Format(KsPopupPayload payload)
    {
        return payload.Format(_entityManager);
    }
}
