using Robust.Shared.GameStates;
using Robust.Shared.ViewVariables;

namespace Content.Shared._KS14.ClownCar;

/// <summary>
///     Someone inside a clown car: parented to it, without collision, until ejected.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true), AutoGenerateComponentPause]
[Access(typeof(KsClownCarSystem))]
public sealed partial class KsClownCarOccupantComponent : Component
{
    /// <summary>
    ///     The car they are inside, kept in step with its occupant list.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid Car;

    /// <summary>
    ///     Whether they are the car's driver, kept in step with the car's driver field.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool IsDriver;

    /// <summary>
    ///     When they may next resist.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan NextResist;
}
