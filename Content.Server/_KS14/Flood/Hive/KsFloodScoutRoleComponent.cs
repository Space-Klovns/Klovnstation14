using Content.Server._KS14.SpawnPicker;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Marks the ghost role that starts an outbreak. Whoever takes it leads the hive if nobody else does yet.
/// </summary>
[RegisterComponent]
public sealed partial class KsFloodScoutRoleComponent : Component
{
    /// <summary>
    /// What the role spawns instead of the spawner's own prototype when the hive cannot take a leader.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId FollowerPrototype;

    /// <summary>
    /// How places for the outbreak are judged.
    /// </summary>
    [DataField]
    public KsSpawnPickerSettings Site = new();

    /// <summary>
    /// How long to wait before looking again when no place was found.
    /// </summary>
    [DataField]
    public TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Whether the spawner was placed by the picker, and so moves if its place has stopped being fair when the role
    /// is taken. One put down by hand stays put.
    /// </summary>
    [DataField]
    public bool Relocatable;

    /// <summary>
    /// Whether a game rule placed the spawner, which makes the outbreak it starts the rule's.
    /// </summary>
    [DataField]
    public bool FromRule;
}
