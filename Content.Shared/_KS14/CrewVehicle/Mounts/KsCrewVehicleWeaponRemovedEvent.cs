namespace Content.Shared._KS14.CrewVehicle.Mounts;

/// <summary>
///     Raised on a crew vehicle's hull, on the server, once a weapon is off its mount while the hull stays: it is being
///         deleted, so whatever else named it must stop.
/// </summary>
[ByRefEvent]
public readonly record struct KsCrewVehicleWeaponRemovedEvent(string MountId, EntityUid Weapon);
