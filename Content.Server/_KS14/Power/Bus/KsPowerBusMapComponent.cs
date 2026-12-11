namespace Content.Server._KS14.Power.Bus;

/// <summary>
///     On a map with a power bus load or a live power bus source, or that had one.
/// </summary>
[RegisterComponent, Access(typeof(KsPowerBusSystem))]
public sealed partial class KsPowerBusMapComponent : Component
{
    /// <summary>
    ///     The sources live on it now, by channel; a channel with none live has no entry.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<int, HashSet<EntityUid>> LiveSources = new();

    /// <summary>
    ///     Every load on it, live or not: what a change of its bus switches, and nothing else.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public HashSet<EntityUid> Loads = new();
}
