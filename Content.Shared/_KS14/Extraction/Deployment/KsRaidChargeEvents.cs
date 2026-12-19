namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     Raised at a raid fixture (<see cref="KsRaidChargedUseSystem{TComp,TDoAfterEvent}"/>) when someone starts holding
///         on to it; for whatever shows the fixture charging.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidChargeStartedEvent(EntityUid UserUid);

/// <summary>
///     Raised at the fixture when that hold ends, completed or cancelled.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidChargeEndedEvent(EntityUid UserUid);
