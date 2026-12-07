using Content.Client.Eui;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Eui;

namespace Content.Client._KS14.Procedural.Editor;

public sealed class KsProcgenHostedEditorEui : BaseEui
{
    private readonly KsProcgenHostedEditorWindow _window = new();

    public KsProcgenHostedEditorEui()
    {
        _window.OnClose += OnClose;
        _window.Panel.Requested += Request;
    }

    public override void Opened() => _window.OpenCentered();

    public override void Closed()
    {
        _window.OnClose -= OnClose;
        _window.Panel.Requested -= Request;
        _window.Close();
        base.Closed();
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is KsProcgenHostedEditorState hosted)
            _window.Panel.ApplyState(hosted);
    }

    private void OnClose() => SendMessage(new CloseEuiMessage());
    private void Request(KsProcgenHostedEditorRequest request) => SendMessage(request);
}
