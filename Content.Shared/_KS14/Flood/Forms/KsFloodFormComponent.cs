using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// A member of the Flood.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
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
    [DataField(required: true)]
    public LocId HiveHelp;

    /// <summary>
    /// The weapon this form starts with in its hands.
    /// </summary>
    [DataField]
    public EntProtoId? Weapon;

    /// <summary>
    /// What this body rises as when an infector revives it. Null if it can't be revived.
    /// </summary>
    [DataField]
    public EntProtoId? RevivesAs;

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
    /// What a player's death threshold is multiplied by when a newly converted host turns into this form.
    /// </summary>
    [DataField]
    public float ConvertedHealthMultiplier = 1.5f;
}
