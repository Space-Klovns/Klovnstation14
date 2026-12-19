using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Doors.Components;

/// <summary>
///     On a door someone is holding open with a crowbar: it cannot close until <see cref="Holder"/> lets go, walks away
///         or stops holding <see cref="Tool"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsDoorHeldOpenComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Holder;

    [DataField, AutoNetworkedField]
    public EntityUid Tool;
}
