using Content.Shared._KS14.NPC;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Members with no way into the hunted room of their own, too far from all of them say, come up behind those that have
///         one and wait there until everyone searches. Left to themselves they hold for the squad's threat, which is the room
///         nobody has gone into yet, or with no spot for that, by the nearest wall to where they stand.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    /// <summary>
    ///     Sends a member on along its way to the waiting spot it was given by <c>NpcHuntEntranceSystem.PickFollowers</c>,
    ///         turn by turn. False if it has none.
    /// </summary>
    private bool TryOrderFollower(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt)
    {
        if (!hunt.Followers.TryGetValue(memberUid, out var staging) || hunt.GridUid is not { } gridUid)
            return false;

        var stageCoordinates = hunt.Entrances[staging.EntranceIndex].StageCoordinates;
        AdvanceStaging(staging, gridUid, Transform(memberUid).Coordinates, stageCoordinates, group.Settings);

        var turning = staging.NextWaypoint < staging.Waypoints.Count;

        // Below its own combat, as any regroup, even while a plan runs the stacking up.
        using (_npcSquadOrderSystem.GivePlanOrders(overCombat: false))
        {
            _npcSquadOrderSystem.SetOrder(memberUid,
                group.IssuerUid,
                NpcOrderKind.Regroup,
                turning ? GetTileCoordinates(gridUid, staging.Waypoints[staging.NextWaypoint]) : stageCoordinates,
                Angle.Zero,
                turning ? WaypointOrderRange : group.Settings.RegroupRange,
                null,
                group.Now);
        }

        return true;
    }
}
