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
}
