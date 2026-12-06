using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Light;

/// <summary>
///     The point light of this entity pulses (<see cref="KsLightPulse"/>). Only the client animates it: the server's
///         light keeps its own energy, so a light that goes out or is changed meanwhile is pulsed from what it is now.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedKsPulsingLightSystem))]
public sealed partial class KsPulsingLightComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public KsLightPulse Pulse = default!;

    /// <summary>
    ///     Client: the light's own energy, which the pulse is a share of.
    /// </summary>
    [ViewVariables]
    public float BaseEnergy;

    /// <summary>
    ///     Client: the energy last written. Anything else found in the light was put there by the server, and is the new
    ///         <see cref="BaseEnergy"/>.
    /// </summary>
    [ViewVariables]
    public float? WrittenEnergy;
}
