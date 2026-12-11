using Content.Client._KS14.Tgui.Windows.SmokeMachine;
using Content.Client.UserInterface;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Chemistry.SmokeMachine;

/// <summary>
///     Sends the window's buttons as predicted messages. The handlers are shared, so the client runs them itself and the
///         window shows the new state at once, and again on each re-prediction until the server has answered.
///         Replaying the messages over the states as well would apply each of them twice.
/// </summary>
public sealed partial class KsSmokeMachineBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private KsTguiSmokeMachineWindow? _window;

    /// <summary>
    ///     The power the open window shows, if it is open.
    /// </summary>
    public bool? ShownOn => _window?.ShownOn;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<KsTguiSmokeMachineWindow>();
        _window.OnSetPower += on => SendPredictedMessage(new KsSmokeMachineSetPowerMessage(on));
        _window.OnSetSetting += setting => SendPredictedMessage(new KsSmokeMachineSetSettingMessage(setting));
        _window.OnPurge += () => SendPredictedMessage(new KsSmokeMachinePurgeMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is KsSmokeMachineBuiState machineState)
            _window?.UpdateState(machineState);
    }
}
