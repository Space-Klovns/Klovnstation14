using Content.Client.Eui;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Eui;

namespace Content.Client._KS14.Procedural.Editor;

public sealed class KsProcgenThemeSourceEui : BaseEui
{
    private readonly KsProcgenThemeSourceWindow _window = new();
    public KsProcgenThemeSourceEui()
    {
        _window.OnClose += OnClose;
        _window.NavigateRequested += Navigate;
        _window.RecoveryRequested += Recover;
    }

    public override void Opened() => _window.OpenCentered();
    public override void Closed()
    {
        _window.OnClose -= OnClose;
        _window.NavigateRequested -= Navigate;
        _window.RecoveryRequested -= Recover;
        _window.Close();
        base.Closed();
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is KsProcgenThemeSourceState source) _window.Panel.ApplyState(source);
    }

    private void OnClose() => SendMessage(new CloseEuiMessage());
    private void Recover(KsProcgenThemeSourceRecover request) => SendMessage(request);
    private void Navigate(KsProcgenThemeSourceNavigate request) => SendMessage(request);
}
