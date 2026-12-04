using Content.Shared.Climbing.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Climbing;

/// <summary>
///     On a climber: the climbables its climb sensor is touching now, kept by <see cref="ClimbSystem"/> as contacts start
///         and end. Walking from one climbable onto another changes it without a new climb. The client draws the climber
///         over the highest of them.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(ClimbSystem))]
public sealed partial class KsClimbSurfacesComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<EntityUid> Climbables = new();
}

/// <summary>
///     Raised on a climber when prediction or the server changed its <see cref="KsClimbSurfacesComponent.Climbables"/>.
/// </summary>
[ByRefEvent]
public record struct KsClimbSurfacesChangedEvent;
