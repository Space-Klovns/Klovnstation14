using Robust.Shared.Network;

namespace Content.Shared._KS14.Extraction.Ownership;

/// <summary>
///     Broadcast after a body is given to a player.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidBodyAssignedEvent(EntityUid BodyUid, NetUserId UserId);
