namespace Content.Server._KS14.NPC.Squad;

/// <summary>
///     Raised on an NPC shooter by <see cref="NpcSquadFireLaneSystem"/> when a friend is in the way of its shot: may it fire
///         anyway? Asked before each shot and again as each round goes, so handlers are pure and give the same answer for
///         the same moment. Handlers only ever set <see cref="CanFire"/> to true; nobody answering keeps the shot held.
/// </summary>
[ByRefEvent]
public record struct KsCanFireThroughFriendEvent(bool CanFire = false);
