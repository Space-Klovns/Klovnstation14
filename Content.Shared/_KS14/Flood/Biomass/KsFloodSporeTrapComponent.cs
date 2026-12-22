using Content.Shared._KS14.Flood;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Swells when a living creature outside the hive steps on it, then bursts into infectors.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodSporeTrapSystem))]
public sealed partial class KsFloodSporeTrapComponent : Component
{
    /// <summary>
    /// When the trap bursts, or null while nobody has set it off.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan? BurstAt;

    /// <summary>
    /// How long the trap swells before it bursts.
    /// </summary>
    [DataField]
    public TimeSpan SwellTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How far the trap shakes while it swells.
    /// </summary>
    [DataField]
    public float SwellJitterAmplitude = 2f;

    /// <summary>
    /// How fast the trap shakes while it swells.
    /// </summary>
    [DataField]
    public float SwellJitterFrequency = 5f;

    /// <summary>
    /// What the trap releases.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId InfectorPrototype;

    /// <summary>
    /// How many infectors it releases, as far as the hive's population cap allows.
    /// </summary>
    [DataField]
    public int Infectors = 4;

    /// <summary>
    /// Played when the trap bursts.
    /// </summary>
    [DataField]
    public SoundSpecifier BurstSound = KsFloodSounds.Path("/Audio/_KS14/Flood/burst.ogg");

    /// <summary>
    /// Heard when the trap is set off and starts to swell.
    /// </summary>
    [DataField]
    public SoundSpecifier SwellSound = new SoundPathSpecifier(
        "/Audio/Effects/Fluids/slosh.ogg",
        AudioParams.Default.WithPitchScale(0.6f).WithVariation(KsFloodSounds.PitchVariation));

    /// <summary>
    /// How many traps may be within <see cref="CrowdRadius"/> of each other.
    /// </summary>
    [DataField]
    public int CrowdLimit = 2;

    /// <summary>
    /// How many tiles away other traps count towards <see cref="CrowdLimit"/>.
    /// </summary>
    [DataField]
    public float CrowdRadius = 3f;

    /// <summary>
    /// How many tiles apart two traps have to lie, however few there are around.
    /// </summary>
    [DataField]
    public float MinSpacing = 1f;
}
