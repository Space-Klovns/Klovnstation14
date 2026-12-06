using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Power;

/// <summary>
///     A machine a player switches on and off by using it: a power receiver it is on is cut off while it is off, and
///         a power supplier on it supplies nothing. Networked, so the switching is predicted.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(SharedKsPowerSwitchSystem))]
public sealed partial class KsPowerSwitchComponent : Component
{
    /// <summary>
    ///     Write through <see cref="SharedKsPowerSwitchSystem.SetOn"/>, which keeps the machine's power in step.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool On = true;

    [DataField]
    public SoundSpecifier? SwitchSound = new SoundPathSpecifier("/Audio/Machines/machine_switch.ogg");

    [DataField]
    public LocId SwitchedOnPopup = "ks-power-switch-on";

    [DataField]
    public LocId SwitchedOffPopup = "ks-power-switch-off";

    [DataField]
    public LocId ExamineText = "ks-power-switch-examine";
}
