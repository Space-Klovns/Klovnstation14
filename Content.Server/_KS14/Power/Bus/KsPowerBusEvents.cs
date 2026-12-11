using Content.Shared._KS14.Power.Bus;

namespace Content.Server._KS14.Power.Bus;

/// <summary>
///     A map's power bus came up (<paramref name="Live"/>) or went down, on <paramref name="Channel"/>. Broadcast, after
///         every load of that channel on the map was switched.
/// </summary>
[ByRefEvent]
public readonly record struct KsPowerBusChangedEvent(EntityUid MapUid, bool Live, int Channel = 0);

/// <summary>
///     Raised, broadcast, when <paramref name="Load"/> joins the bus of <paramref name="MapUid"/> (its map init, a move
///         to another map, <see cref="KsPowerBusSystem.RejoinLoads"/>): what is set in <see cref="Channel"/> is the
///         channel it follows. It starts as the load's own <see cref="KsPowerBusLoadComponent.Channel"/>. A handler
///         sets it only for loads it has an opinion about, and the same answer every time for the same load.
/// </summary>
[ByRefEvent]
public record struct KsPowerBusGetLoadChannelEvent(EntityUid Load, EntityUid MapUid, int Channel);
