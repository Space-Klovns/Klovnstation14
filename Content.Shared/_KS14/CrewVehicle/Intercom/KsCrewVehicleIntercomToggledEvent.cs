namespace Content.Shared._KS14.CrewVehicle.Intercom;

/// <summary>
///     Raised on a crew vehicle's hull when its intercom is switched on or off, by whatever means. Not raised for a
///         <c>SetEnabled</c> that changes nothing.
/// </summary>
/// <remarks>
///     Raised on both sides, so on a predicting client as well; a handler that must run once gates itself on
///         <c>IsFirstTimePredicted</c>.
/// </remarks>
[ByRefEvent]
public readonly record struct KsCrewVehicleIntercomToggledEvent(bool Enabled);
