using Robust.Shared.GameStates;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     Makes the entity glow under night vision for <see cref="Duration"/> after <see cref="StartTime"/>, fading out:
///         a hot spent casing, say. Stays on the entity afterwards; setting <see cref="StartTime"/> again glows again.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState]
public sealed partial class PhosphorNightVisionGlowComponent : Component
{
    /// <summary>
    ///     How much of the night vision's light colour the glow starts at.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Scale = 0.5f;

    /// <summary>
    ///     When the glow started. <see cref="TimeSpan.MaxValue"/> until it has.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public TimeSpan StartTime = TimeSpan.MaxValue;

    [DataField, AutoNetworkedField]
    public TimeSpan Duration = TimeSpan.Zero;
}
