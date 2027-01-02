using Content.Shared.Alert;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Raised on an infector once it is on a host, whether latched here or told of by the server.
/// </summary>
[ByRefEvent]
public readonly record struct KsFloodAttachedEvent(EntityUid HostUid);

/// <summary>
/// Raised on an infector once it is off its host, whatever took it off. Either may be terminating.
/// </summary>
[ByRefEvent]
public readonly record struct KsFloodDetachedEvent(EntityUid HostUid);

/// <summary>
/// Raised when the player of a latched infector clicks the alert to let go.
/// </summary>
public sealed partial class KsFloodReleaseAlertEvent : BaseAlertEvent;

/// <summary>
/// Server to the player of a living host alone: the infector on them has just bitten.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsFloodBiteFeltEvent : EntityEventArgs;
