namespace Content.Shared._KS14.Power.Bus;

/// <summary>
///     Draws its power from the power bus of its map, and from nothing else: at map init it is cut off from cables and
///         loses any battery of its own, and from then on it has power exactly while a
///         <see cref="KsPowerBusSourceComponent"/> on its map is live. It needs a power receiver, which the bus switches
///         by whether it needs power: the load then sees the bus as ordinary power coming and going.
/// </summary>
[RegisterComponent, Access(typeof(SharedKsPowerBusSystem))]
public sealed partial class KsPowerBusLoadComponent : Component
{
    /// <summary>
    ///     The map whose bus it follows: the one it is on, from its map init; null before.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? BusMap;

    /// <summary>
    ///     The channel of the bus it follows unless something answers otherwise when it joins (a
    ///         <c>KsPowerBusGetLoadChannelEvent</c> handler). 0 is the plain bus.
    /// </summary>
    [DataField]
    public int Channel;

    /// <summary>
    ///     The channel it follows now, as joined.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public int BusChannel;
}
