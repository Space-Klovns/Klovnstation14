using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     A night vision source: gives the entity it is on, or with <see cref="RelayOverlay"/> whoever wears it, the
///         night vision screen effect while <see cref="Enabled"/>. Originally from Monolith.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(SharedPhosphorNightVisionSystem))]
public sealed partial class PhosphorNightVisionComponent : Component
{
    /// <summary>
    ///     Whether this source is switched on. Switching it on or off only starts the put-on or take-off animation;
    ///         whether the effect is working right now is the client's <c>PhosphorNightVisionSystem.EffectActive</c>.
    ///         Off by default, so that a helmet with night vision doesn't flash its wearer.
    /// </summary>
    /// <seealso cref="SharedPhosphorNightVisionSystem.SetEnabled"/>
    [DataField, AutoNetworkedField]
    public bool Enabled;

    /// <summary>
    ///     Whether this source wins over the others the viewer has. The first prioritised one is used; otherwise the
    ///         last one found.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Prioritized = true;

    /// <summary>
    ///     Whether this gives night vision to whoever wears it, rather than to itself.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool RelayOverlay;

    /// <summary>
    ///     The action that toggles the night vision; none if null. Given to the wearer with <see cref="RelayOverlay"/>,
    ///         to this entity otherwise.
    /// </summary>
    [DataField]
    public EntProtoId? Action;

    [DataField]
    public EntityUid? ActionEntity;

    /// <summary>
    ///     Overall colour modulation over the night vision image. Transparent, so none, by default.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Color OverlayColor = Color.Transparent;

    /// <summary>
    ///     Light added to the whole scene before it is amplified: what makes things visible in complete darkness.
    ///         Its magnitude combines with <see cref="Amplification"/> to set the image's brightness.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Color LightingColor = new(1f, 1f, 1f, 0.15f);

    /// <summary>
    ///     The phosphor's colour, which the whole image is shown in.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Color PhosphorColor = new(0f, 1f, 0f, 1f);

    /// <summary>
    ///     How much the night vision multiplies the light it sees. Ambient light blows the image out because of this.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Amplification = 32f;

    /// <summary>
    ///     Whether the image is a cone in front of the viewer rather than the whole screen.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool IsCone;

    /// <summary>
    ///     The cone's width, in degrees.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float ConeAngle = 90f;

    /// <summary>
    ///     Softness of the cone's sides, in degrees.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float ConeFeather = 5f;

    /// <summary>
    ///     How far the cone reaches from the viewer, in screens.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float ConeDistance = 0.5f;

    /// <summary>
    ///     Softness of the cone's far end, in screens.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float ConeDistanceFeather = 0.05f;

    /// <summary>
    ///     How the night vision image comes and goes.
    /// </summary>
    [DataField]
    public PhosphorNightVisionAnimation Animation = PhosphorNightVisionAnimation.Wipe;

    /// <summary>
    ///     How long <see cref="Animation"/> takes, either way.
    /// </summary>
    [DataField]
    public TimeSpan WearAnimationDuration = TimeSpan.FromSeconds(0.5d);

    /// <summary>
    ///     Played to the viewer alone when switched on.
    /// </summary>
    [DataField]
    public SoundSpecifier? OnSound;

    /// <summary>
    ///     Played to the viewer alone when switched off.
    /// </summary>
    [DataField]
    public SoundSpecifier? OffSound;
}

/// <summary>
///     How a night vision image comes and goes.
/// </summary>
public enum PhosphorNightVisionAnimation : byte
{
    /// <summary>
    ///     As goggles are put on and taken off: a wipe to black and back, with the image swapped in or out at its
    ///         darkest, halfway.
    /// </summary>
    Wipe,

    /// <summary>
    ///     The image fades in and out over the plain scene, for eyes that see in the dark by themselves.
    /// </summary>
    Fade,
}

public sealed partial class TogglePhosphorNightVisionEvent : InstantActionEvent;
