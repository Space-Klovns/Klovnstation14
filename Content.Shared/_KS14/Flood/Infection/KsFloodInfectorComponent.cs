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
    public SoundSpecifier LatchSound = new SoundPathSpecifier("/Audio/Effects/buckle.ogg");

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
    public SoundSpecifier BiteSound = new SoundPathSpecifier("/Audio/_KS14/Flood/bite.ogg");

    /// <summary>
    /// How long it must stay on a corpse to convert it.
    /// </summary>
    [DataField]
    public TimeSpan ConversionTime = TimeSpan.FromSeconds(12);

    /// <summary>
    /// How far a corpse jitters during conversion.
    /// </summary>
    [DataField]
    public float ConversionJitterAmplitude = 4f;

    /// <summary>
    /// How fast a corpse jitters during conversion.
    /// </summary>
    [DataField]
    public float ConversionJitterFrequency = 6f;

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
