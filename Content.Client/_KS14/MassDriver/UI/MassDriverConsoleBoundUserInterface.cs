using System.Linq;
using Content.Shared._KS14.MassDriver;
using Content.Shared._KS14.MassDriver.Components;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.MassDriver.UI;

/// <summary>
///     Shows the first driver linked to the console. What the player sets goes to every linked driver.
/// </summary>
[UsedImplicitly]
public sealed partial class MassDriverConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [ViewVariables]
    private MassDriverConsoleMenu? _menu;

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<MassDriverConsoleMenu>();

        _menu.OnLaunchButtonPressed += () => SendMessage(new MassDriverLaunchMessage());
        _menu.OnModeButtonPressed += mode => SendPredictedMessage(new MassDriverModeMessage(mode));
        _menu.OnThrowDistance += distance => SendPredictedMessage(new MassDriverThrowDistanceMessage(distance));
        _menu.OnThrowSpeed += speed => SendPredictedMessage(new MassDriverThrowSpeedMessage(speed));
        _menu.OnSliderReleased += Update;

        Update();
    }

    public override void Update()
    {
        base.Update();

        if (_menu == null || !EntMan.TryGetComponent<MassDriverConsoleComponent>(Owner, out var consoleComponent))
            return;

        _menu.SetLinked(consoleComponent.MassDrivers.Count > 0);

        if (EntMan.TryGetComponent<MassDriverComponent>(consoleComponent.MassDrivers.FirstOrDefault(), out var driverComponent))
            _menu.UpdateDriver(driverComponent);
    }
}
