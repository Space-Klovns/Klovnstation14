using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Looks for a place to start the outbreak, and becomes the overseer there.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentPause, Access(typeof(KsSharedFloodScoutSystem))]
public sealed partial class KsFloodScoutComponent : Component
{
    /// <summary>
    /// When a scout without a player is deleted.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? AbandonAt;

    /// <summary>
    /// How long a scout can be without a player before it is deleted.
    /// </summary>
    [DataField]
    public TimeSpan AbandonDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The body the hive starts with once the scout places it.
    /// </summary>
    [DataField]
    public EntProtoId OverseerPrototype = "KsFloodOverseer";

    /// <summary>
    /// A scout cannot become the overseer with crew this close.
    /// </summary>
    [DataField]
    public float ExposureRange = 7f;

    /// <summary>
    /// A scout cannot become the overseer with crew this close and in sight.
    /// </summary>
    [DataField]
    public float ExposureSightRange = 13f;
}
