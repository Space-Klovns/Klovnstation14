using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// A camera that moves tile by tile: an overseer's view, or a scout's (<see cref="KsFloodScoutComponent"/>).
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
    /// The directions held when one was last pressed, until the view steps that way.
    /// Without it, a key tapped between two steps would do nothing.
    /// </summary>
    [DataField, AutoNetworkedField]
    public MoveButtons PendingStep;

    /// <summary>
    /// Shortest time between two steps.
    /// </summary>
    [DataField]
    public TimeSpan StepDelay = TimeSpan.FromSeconds(0.15);

    /// <summary>
    /// Whether the view only steps onto carpet. If not, it steps onto any floor.
    /// </summary>
    [DataField]
    public bool CarpetOnly = true;
}
