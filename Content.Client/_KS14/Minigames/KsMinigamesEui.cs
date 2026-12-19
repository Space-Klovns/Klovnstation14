using Content.Client._KS14.Minigames.UI;
using Content.Client.Eui;
using Content.Shared._KS14.Minigames;
using Content.Shared.Eui;
using JetBrains.Annotations;

namespace Content.Client._KS14.Minigames;

/// <summary>One viewer's minigames session: shows the server's state in the window and sends its actions back.</summary>
[UsedImplicitly]
public sealed class KsMinigamesEui : BaseEui
{
    private readonly KsMinigamesWindow _window = new();

    public KsMinigamesEui()
    {
        _window.MessageRequested += message => SendMessage(message);
        _window.OnClose += () => SendMessage(new CloseEuiMessage());
    }

    public override void Opened()
    {
        base.Opened();
        _window.OpenCentered();
    }

    public override void HandleState(EuiStateBase state)
    {
        base.HandleState(state);
        if (state is KsMinigamesEuiState cast)
            _window.SetState(cast);
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);
        if (msg is KsMinigamesRefusedMessage refused)
            _window.ShowRefusal(refused.Reason);
    }

    public override void Closed()
    {
        base.Closed();
        _window.Close();
    }
}
