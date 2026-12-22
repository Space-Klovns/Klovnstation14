using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Shows the hive where an order was given.
/// </summary>
[RegisterComponent, NetworkedComponent, Access(typeof(KsSharedFloodOrderSystem))]
public sealed partial class KsFloodOrderMarkerComponent : Component
{
    /// <summary>
    /// Whether this marks an attack rather than a rally.
    /// </summary>
    [DataField]
    public bool Attack;
}
