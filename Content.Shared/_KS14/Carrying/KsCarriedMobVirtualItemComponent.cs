using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Carrying;

/// <summary>
///     A virtual item spawned in a carrier's hand for someone they are fireman-carrying.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsCarriedMobVirtualItemComponent : Component;
