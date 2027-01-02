using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     Makes the entity glow under night vision for <see cref="Duration"/> after <see cref="StartTime"/>, fading out:
///         a hot spent casing, say. Stays on the entity afterwards; setting <see cref="StartTime"/> again glows again.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(SharedGunSystem))] // lit as a cartridge is ejected
public sealed partial class PhosphorNightVisionGlowComponent : Component
{
    /// <summary>
    ///     How much of the night vision's light colour the glow starts at.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Scale = 0.5f;

    /// <summary>
    ///     When the glow started. Null until it has.
    /// </summary>
    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan? StartTime;

    [DataField, AutoNetworkedField]
    public TimeSpan Duration = TimeSpan.Zero;
}
