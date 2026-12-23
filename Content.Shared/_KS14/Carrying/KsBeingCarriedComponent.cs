using Robust.Shared.GameStates;
using Robust.Shared.ViewVariables;

namespace Content.Shared._KS14.Carrying;

/// <summary>
///     Someone carried on <see cref="Carrier"/>'s back. Parented to the carrier, without collision, until put down.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(KsFiremanCarrySystem))]
public sealed partial class KsBeingCarriedComponent : Component
{
    /// <summary>
    ///     Whoever carries them, kept in step with <see cref="KsCarryingComponent.Carried"/>.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid Carrier;
}
