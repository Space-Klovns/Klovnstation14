using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Puts the ghost role that starts an outbreak somewhere fair on a station.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodOutbreakRuleSystem))]
public sealed partial class KsFloodOutbreakRuleComponent : Component
{
    [DataField(required: true)]
    public EntProtoId<KsFloodScoutRoleComponent> Spawner;

    /// <summary>
    /// The grid the spawner is still to be placed on. Null once it is.
    /// </summary>
    [DataField]
    public EntityUid? PendingGrid;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextAttempt;
}
