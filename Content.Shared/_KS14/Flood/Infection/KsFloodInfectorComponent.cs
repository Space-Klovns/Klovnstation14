using Content.Shared._KS14.Flood;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Damage;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// A form that latches onto bodies, kills them, and turns the corpses into new forms.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodInfectorSystem))]
public sealed partial class KsFloodInfectorComponent : Component
{
    /// <summary>
    /// When it bites next is only its own player's business.
    /// </summary>
    public override bool SendOnlyToOwner => true;

    /// <summary>
    /// The body it is latched onto.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Host;

    /// <summary>
    /// When it can next bite its host, or latch if it has none.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextBite;

    /// <summary>
    /// When its host turns into a new form, or null while the host lives.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? ConvertAt;

    /// <summary>
    /// Whether its player already knows that the hive has no room for what this host would become.
    /// </summary>
    [DataField]
    public bool ToldHiveFull;

    /// <summary>
    /// How close a body must be to latch onto it.
    /// </summary>
    [DataField]
    public float LatchRange = 1.5f;

    /// <summary>
    /// How long after coming off a host it can latch again.
    /// </summary>
    [DataField]
    public TimeSpan LatchCooldown = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Played on the host when the infector latches onto it.
    /// </summary>
    [DataField]
    public SoundSpecifier LatchSound = KsFloodSounds.Collection("KsFloodLatch");

    /// <summary>
    /// Played to the player of a living host alone, loud, when the infector latches onto them.
    /// </summary>
    [DataField]
    public SoundSpecifier HostWarningSound = KsFloodSounds.Path("/Audio/Effects/demon_attack1.ogg", volume: 4f);

    /// <summary>
    /// How hard a bite jolts the host's view.
    /// </summary>
    [DataField]
    public float BiteCameraKick = 0.6f;

    /// <summary>
    /// Played on the host when it shakes the infector off, or the infector lets go.
    /// </summary>
    [DataField]
    public SoundSpecifier DetachSound = KsFloodSounds.Collection("KsFloodDetach");

    /// <summary>
    /// The time between bites.
    /// </summary>
    [DataField]
    public TimeSpan BiteInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// What a bite does to a living host.
    /// </summary>
    [DataField(required: true)]
    public DamageSpecifier BiteDamage = default!;

    /// <summary>
    /// Played with every bite.
    /// </summary>
    [DataField]
    public SoundSpecifier BiteSound = KsFloodSounds.Path("/Audio/_KS14/Flood/bite.ogg");

    /// <summary>
    /// How long it must stay on a corpse to convert it.
    /// </summary>
    [DataField]
    public TimeSpan ConversionTime = TimeSpan.FromSeconds(12);

    /// <summary>
    /// The time between bites by the end of a conversion, as a fraction of <see cref="BiteInterval"/>. It shortens
    /// steadily until then.
    /// </summary>
    [DataField]
    public float ConversionBiteIntervalScale = 0.25f;

    /// <summary>
    /// Played on the host as it turns into a new form.
    /// </summary>
    [DataField]
    public SoundSpecifier ConvertedSound = KsFloodSounds.Collection("gib");

    /// <summary>
    /// Heard when a fallen form is revived.
    /// </summary>
    [DataField]
    public SoundSpecifier ReanimateSound = KsFloodSounds.Collection("KsFloodBirth");

    /// <summary>
    /// How much blood each bite sprays from a living host, on the scale of <c>BloodSpraySystem</c>.
    /// </summary>
    [DataField]
    public float BiteBloodSpray = 8f;

    /// <summary>
    /// How long a living host jitters after a bite.
    /// </summary>
    [DataField]
    public TimeSpan BiteJitterTime = TimeSpan.FromSeconds(0.4);

    /// <summary>
    /// How far a corpse jitters as its conversion begins, and a living host when bitten.
    /// </summary>
    [DataField]
    public float JitterAmplitude = 2f;

    /// <summary>
    /// How far a corpse jitters by the end of its conversion.
    /// </summary>
    [DataField]
    public float ConversionJitterAmplitude = 8f;

    /// <summary>
    /// How fast a host jitters.
    /// </summary>
    [DataField]
    public float JitterFrequency = 6f;

    /// <summary>
    /// The action a living host gets to shake it off.
    /// </summary>
    [DataField]
    public EntProtoId ResistAction = "KsFloodActionResist";

    /// <summary>
    /// How close a fallen combat form must be to reanimate it.
    /// </summary>
    [DataField]
    public float ReanimateRange = 2f;

    /// <summary>
    /// How the forms made from hosts of particular species look.
    /// </summary>
    [DataField, Access(typeof(KsSharedFloodInfectorSystem), Other = AccessPermissions.ReadExecute)]
    public Dictionary<ProtoId<SpeciesPrototype>, KsFloodLook> SpeciesLooks = new();

    /// <summary>
    /// What a humanoid host turns into.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId HumanoidForm;

    /// <summary>
    /// What a host that is not humanoid turns into.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId AnimalForm;
}
