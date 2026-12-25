namespace Content.Server._KS14.NPC.Squad;

/// <summary>
///     Raised (broadcast) by <see cref="NpcSquadSystem"/> when a squad is gone, however it came about: everything kept
///         about <paramref name="SquadUid"/> elsewhere can be dropped. Its members have been let go of already.
/// </summary>
/// <remarks>
///     Its own event because the squad system already handles the squad's <see cref="ComponentShutdown"/>, and only one
///         system may.
/// </remarks>
[ByRefEvent]
public readonly record struct NpcSquadDisbandedEvent(EntityUid SquadUid);
