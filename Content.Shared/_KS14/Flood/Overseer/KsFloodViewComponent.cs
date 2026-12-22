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
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextStep;

    [DataField]
    public TimeSpan StepDelay = TimeSpan.FromSeconds(0.15);

    [DataField]
    public bool Scouting;

    /// <summary>
    /// When a scout without a player is deleted.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? AbandonAt;

    [DataField]
    public TimeSpan AbandonDelay = TimeSpan.FromMinutes(1);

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
