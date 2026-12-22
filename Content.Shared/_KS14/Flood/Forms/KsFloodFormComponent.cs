using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// A member of the Flood.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodFormSystem))]
public sealed partial class KsFloodFormComponent : Component
{
    /// <summary>
    /// Which form this body is.
    /// </summary>
    [DataField(required: true)]
    public KsFloodFormKind Form;

    /// <summary>
    /// What the hive window tells a player in this form about playing it.
    /// </summary>
    [DataField]
    public LocId HiveHelp = "ks-flood-help-combat";

    /// <summary>
    /// The weapon this form starts with in its hands.
    /// </summary>
    [DataField]
    public EntProtoId? Weapon;

    /// <summary>
    /// Whether this body has used up the one time that it can be reanimated.
    /// </summary>
    [DataField]
    public bool Reanimated;

    /// <summary>
    /// Whether this body belongs to a converted player and has the extra health. Evolving keeps it.
    /// </summary>
    [DataField]
    public bool HostBonus;

    /// <summary>
    /// Whether this form is cut off from the chorus because the hive lost its overseer.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Silenced;

    /// <summary>
    /// How much damage standing on carpet heals each <see cref="HealInterval"/>.
    /// </summary>
    [DataField]
    public FixedPoint2 CarpetHealing = 2.5;

    /// <summary>
    /// How often carpet heals.
    /// </summary>
    [DataField]
    public TimeSpan HealInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// When carpet next heals this form.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextHeal;

    /// <summary>
    /// What a player's death threshold is multiplied by when a newly converted host turns into this form.
    /// </summary>
    [DataField]
    public float ConvertedHealthMultiplier = 1.5f;
}
