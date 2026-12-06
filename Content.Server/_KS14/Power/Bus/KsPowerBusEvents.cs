namespace Content.Server._KS14.Power.Bus;

/// <summary>
///     A map's power bus came up (<paramref name="Live"/>) or went down. Broadcast, after every load on the map was
///         switched.
/// </summary>
[ByRefEvent]
public readonly record struct KsPowerBusChangedEvent(EntityUid MapUid, bool Live);
