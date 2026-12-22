using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Doors.Components;

/// <summary>
///     On a door someone is holding open with a prying tool: it cannot close until <see cref="Holder"/> lets go, walks away
///         or stops holding <see cref="Tool"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsDoorHoldOpenSystem))]
public sealed partial class KsDoorHeldOpenComponent : Component
{
    /// <summary>
    ///     Who is holding the door open.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Holder;

    /// <summary>
    ///     The prying tool <see cref="Holder"/> holds it open with.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Tool;
}
