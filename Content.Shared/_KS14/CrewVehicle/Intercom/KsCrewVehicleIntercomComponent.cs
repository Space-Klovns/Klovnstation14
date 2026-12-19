using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.CrewVehicle.Intercom;

/// <summary>
///     A crew vehicle with an intercom: the hull's loudspeaker. While it is on, what is said, and what plays, inside the
///         vehicle is broadcast from the hull to those outside. Switched at the vehicle's dash
///         (<see cref="KsCrewVehicleIntercomPanelComponent"/>).
/// </summary>
/// <remarks>
///     <see cref="Enabled"/> changes only through <see cref="KsCrewVehicleIntercomSystem.SetEnabled"/>. The ranges are
///         read by the server's systems that carry chat, voice and music out of the hull.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsCrewVehicleIntercomSystem))]
public sealed partial class KsCrewVehicleIntercomComponent : Component
{
    /// <summary>
    ///     Whether the intercom is on. Read-only in VV: the setter keeps the clients, and whatever follows the switch,
    ///         in step, and VV would write past it.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool Enabled;

    /// <summary>
    ///     How far from the hull, in tiles, ordinary speech from inside is heard while the intercom is on. Whispers are
    ///         not amplified. Never less than the voice's own range.
    /// </summary>
    [DataField]
    public float ChatRange = 20f;

    /// <summary>
    ///     How far from the hull spoken voice from inside carries while the intercom is on.
    /// </summary>
    [DataField]
    public float VoiceRange = 20f;

    /// <summary>
    ///     How far from the hull the dash jukebox's music carries while the intercom is on.
    /// </summary>
    [DataField]
    public float MusicRange = 20f;

    /// <summary>
    ///     Played at the dash when the intercom is switched, on or off.
    /// </summary>
    [DataField]
    public SoundSpecifier? ToggleSound;
}
