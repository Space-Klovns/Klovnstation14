namespace Content.Server._KS14.Power.Bus;

/// <summary>
///     On a map with a live power bus source, or that had one: the sources live on it now.
/// </summary>
[RegisterComponent, Access(typeof(KsPowerBusSystem))]
public sealed partial class KsPowerBusMapComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public HashSet<EntityUid> LiveSources = new();
}
