namespace Content.Shared._KS14.Arrivals;

/// <summary>
///     Placed on an arrivals shuttle where a latejoiner is spawned, normally on top of a passenger seat. Unlike the
///         seat, the marker can't be destroyed, so a shuttle that has lost its seats still has somewhere to put
///         people. Seats that must not be used (the cockpit's) get no marker.
/// </summary>
[RegisterComponent]
public sealed partial class KsArrivalsSeatMarkerComponent : Component;
