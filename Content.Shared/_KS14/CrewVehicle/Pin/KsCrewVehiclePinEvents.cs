using Content.Shared.Alert;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     Breaking free from under the hulls.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsCrewVehiclePinEscapeDoAfterEvent : SimpleDoAfterEvent;

/// <summary>
///     Clicking the pinned alert tries to break free.
/// </summary>
public sealed partial class KsCrewVehiclePinAlertEvent : BaseAlertEvent;
