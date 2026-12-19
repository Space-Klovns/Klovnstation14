using Content.Server.EUI;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Eui;

namespace Content.Server._KS14.Minigames;

/// <summary>One viewer's minigames window: state and message handling both belong to the UI system.</summary>
public sealed class KsMinigamesEui(KsMinigamesUiSystem uiSystem, IEntityManager entityManager) : BaseEui
{
    public override void Opened()
    {
        base.Opened();
        StateDirty();
    }

    public override EuiStateBase GetNewState() => uiSystem.BuildState(Player);

    public override void Closed()
    {
        base.Closed();
        uiSystem.OnEuiClosed(Player);
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        if (uiSystem.HandleMessage(Player, msg) is { } refusal)
            SendMessage(new KsMinigamesRefusedMessage(refusal.ToPayload(entityManager)));
    }
}
