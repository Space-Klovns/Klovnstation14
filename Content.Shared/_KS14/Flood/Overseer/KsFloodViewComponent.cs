using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// A camera that moves tile by tile: either an overseer's view, which stays on carpet,
/// or a scout looking for a place to become the overseer.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause,
 Access(typeof(KsSharedFloodViewSystem))]
public sealed partial class KsFloodViewComponent : Component
{
    /// <summary>
    /// When the view may next step.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextStep;

    /// <summary>
    /// Shortest time between two steps.
    /// </summary>
    [DataField]
    public TimeSpan StepDelay = TimeSpan.FromSeconds(0.15);

    /// <summary>
    /// Whether this view is still choosing where the hive starts.
    /// </summary>
    [DataField]
    public bool Scouting;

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
