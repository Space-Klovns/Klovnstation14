using System.Numerics;
using Content.Server.Shuttles.Systems;

namespace Content.Server._KS14.Arrivals;

/// <summary>
///     Marks an arrivals shuttle that waits on a holding map until someone spawns aboard it, rather than looping
///         to a terminal.
/// </summary>
[RegisterComponent, Access(typeof(ArrivalsSystem))]
public sealed partial class KsArrivalsOnDemandComponent : Component
{
    /// <summary>
    ///     The map the shuttle idles on.
    /// </summary>
    [ViewVariables]
    public EntityUid HoldingMap;

    /// <summary>
    ///     Where on the holding map the shuttle parks.
    /// </summary>
    [ViewVariables]
    public Vector2 HoldingPosition;

    /// <summary>
    ///     When the shuttle last landed at the station. Boarding can only push its departure back so far from here.
    /// </summary>
    [ViewVariables]
    public TimeSpan DockedAt;
}
