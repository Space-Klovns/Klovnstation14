using Content.Client._KS14.Tgui.Windows.SmokeMachine;
using Content.Client.UserInterface;
using Content.Shared._KS14.Chemistry.SmokeMachine;
using Content.Shared.Chemistry.EntitySystems;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Chemistry.SmokeMachine;

/// <summary>
///     Sends the window's buttons as predicted messages and shows the machine's component and tank. The handlers are
///         shared, so the client runs them itself and the window shows the new state at once, until the server's state
///         arrives.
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
        Update();
    }

    public override void Update()
    {
        if (_window == null
            || !EntMan.TryGetComponent(Owner, out KsSmokeMachineComponent? machine))
            return;

        var solutionContainerSystem = EntMan.System<SharedSolutionContainerSystem>();
        solutionContainerSystem.TryGetSolution(Owner, machine.Solution, out _, out var tank);
        _window.Update(machine, tank);
    }
}
