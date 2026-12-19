using Robust.Shared.GameStates;
using Robust.Shared.ViewVariables;

namespace Content.Shared._KS14.Carrying;

/// <summary>
///     Someone carrying <see cref="Carried"/> on their back.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsFiremanCarrySystem))]
public sealed partial class KsCarryingComponent : Component
{
    /// <summary>
    ///     The entity carried, kept in step with <see cref="KsBeingCarriedComponent.Carrier"/>.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid Carried;
}
