using Robust.Shared.Audio;
using Content.Shared._KS14.Flood;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// A nest that releases carriers and lays carpet around itself.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodGrowthSystem))]
public sealed partial class KsFloodGrowthComponent : Component
{
    // Only sent to those who may know the countdown: KsSharedFloodFormSystem.CanSeeHiveInfo.
    public override bool SessionSpecific => true;

    /// <summary>
    /// What keeps the next carrier from coming, if anything. The countdown is not shown meanwhile.
    /// </summary>
    [DataField, AutoNetworkedField]
    public KsFloodSpawnHold Hold;

    /// <summary>
    /// When the next carrier comes. Zero on a predicted growth, which has no deadline from the server yet.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField, AutoNetworkedField]
    public TimeSpan NextSpawn;

    /// <summary>
    /// Whether the growth has warned of the coming carrier.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Warned;

    /// <summary>
    /// What the growth releases.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId SpawnPrototype;

    /// <summary>
    /// Heard when the growth starts to warn of a release.
    /// </summary>
    [DataField]
    public SoundSpecifier WarningSound = new SoundPathSpecifier(
        "/Audio/Effects/Fluids/slosh.ogg",
        AudioParams.Default.WithPitchScale(0.5f).WithVariation(KsFloodSounds.PitchVariation));

    /// <summary>
    /// Heard as the growth releases what it bred.
    /// </summary>
    [DataField]
    public SoundSpecifier SpawnSound = KsFloodSounds.Collection("KsFloodBirth");

    /// <summary>
    /// The time from one carrier to the next.
    /// </summary>
    [DataField]
    public TimeSpan SpawnInterval = TimeSpan.FromSeconds(120);

    /// <summary>
    /// How long before a carrier comes the growth warns of it.
    /// </summary>
    [DataField]
    public TimeSpan WarningTime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How far the growth shakes while it warns.
    /// </summary>
    [DataField]
    public float WarningJitterAmplitude = 2f;

    /// <summary>
    /// How fast the growth shakes while it warns.
    /// </summary>
    [DataField]
    public float WarningJitterFrequency = 5f;

    /// <summary>
    /// When the server next looks for a reason to hold the growth. Not saved: it may look again at once.
    /// </summary>
    public TimeSpan NextHoldCheck;

    /// <summary>
    /// The living carriers it released.
    /// </summary>
    [DataField]
    public List<EntityUid> Offspring = new();

    /// <summary>
    /// How many of its carriers may live at once.
    /// </summary>
    [DataField]
    public int MaxOffspring = 3;

    /// <summary>
    /// How many living forms within <see cref="CrowdRange"/> hold it.
    /// </summary>
    [DataField]
    public int CrowdLimit = 3;

    /// <summary>
    /// How far around itself it looks for <see cref="CrowdLimit"/>, in tiles.
    /// </summary>
    [DataField]
    public float CrowdRange = 7f;

    /// <summary>
    /// When it next lays carpet.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextLay;

    /// <summary>
    /// How it lays carpet.
    /// </summary>
    [DataField(required: true)]
    public KsFloodCarpetLaying CarpetLaying = default!;
}
