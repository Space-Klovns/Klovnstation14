using Content.Client._KS14.Tgui.Windows.SmokeMachine;
using Content.Client.UserInterface;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Robust.Client.Timing;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Chemistry.SmokeMachine;

/// <summary>
///     Sends the window's buttons as predicted messages, and lays the ones the server hasn't answered over its states so
///         the switch and setting don't snap back.
/// </summary>
public sealed partial class KsSmokeMachineBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private IClientGameTiming _gameTiming = default!;

    private KsTguiSmokeMachineWindow? _window;
    private BuiPredictionState? _prediction;

    protected override void Open()
    {
        base.Open();

        _prediction = new BuiPredictionState(this, _gameTiming);
        _window = this.CreateWindow<KsTguiSmokeMachineWindow>();
        _window.OnTogglePower += () => _prediction.SendMessage(new KsSmokeMachineTogglePowerMessage());
        _window.OnSetSetting += setting => _prediction.SendMessage(new KsSmokeMachineSetSettingMessage(setting));
        _window.OnPurge += () => _prediction.SendMessage(new KsSmokeMachinePurgeMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not KsSmokeMachineBuiState machineState || _prediction == null)
            return;

        foreach (var message in _prediction.MessagesToReplay())
        {
            switch (message)
            {
                case KsSmokeMachineTogglePowerMessage:
                    machineState.On = !machineState.On;
                    break;
                case KsSmokeMachineSetSettingMessage setSetting when setSetting.Setting >= 1 && setSetting.Setting <= machineState.MaxSetting:
                    machineState.Setting = setSetting.Setting;
                    break;
                case KsSmokeMachinePurgeMessage:
                    machineState.Volume = 0;
                    machineState.Contents.Clear();
                    break;
            }
        }

        _window?.UpdateState(machineState);
    }
}
