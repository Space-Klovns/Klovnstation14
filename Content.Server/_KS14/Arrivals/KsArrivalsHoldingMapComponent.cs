using Content.Server.Shuttles.Systems;

namespace Content.Server._KS14.Arrivals;

/// <summary>
///     The otherwise empty map an on-demand arrivals shuttle idles on.
/// </summary>
[RegisterComponent, Access(typeof(ArrivalsSystem))]
public sealed partial class KsArrivalsHoldingMapComponent : Component
{
    /// <summary>
    ///     How many shuttles have been parked here, so that each gets its own spot.
    /// </summary>
    [ViewVariables]
    public int ShuttleCount;
}
