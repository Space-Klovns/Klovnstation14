using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Members with no way into the hunted room of their own, too far from all of them say, come up behind those that have
///         one and wait there until everyone searches. Left to themselves they hold for the squad's threat, which is the room
///         nobody has gone into yet, or with no spot for that, by the nearest wall to where they stand.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    /// <summary>
    ///     Gives every member without a way in the nearest waiting spot anyone was sent to that it can walk to round the room,
    ///         within <see cref="NpcSquadTacticsSettings.MaxFollowDistance"/>. One that would have to go through the room
    ///         gets none: it would walk in on the hostile alone.
    /// </summary>
    private void PickFollowers(NpcSquadGroup group, NpcHunt hunt, Entity<MapGridComponent> grid)
    {
        if (hunt.StagedMembers.Count == 0 || _freeMembers.Count == 0)
            return;

        var avoidTiles = GetAvoidTiles(hunt);

        foreach (var memberUid in _freeMembers)
        {
            var transformComponent = Transform(memberUid);
            if (transformComponent.GridUid != grid.Owner)
                continue;

            if (TryFindFollowRoute(memberUid, hunt, grid, _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates), avoidTiles, group.Settings.MaxFollowDistance) is { } staging)
                hunt.Followers[memberUid] = staging;
        }
    }

    private NpcHuntStaging? TryFindFollowRoute(EntityUid memberUid,
        NpcHunt hunt,
        Entity<MapGridComponent> grid,
        Vector2i memberTile,
        HashSet<Vector2i> avoidTiles,
        int maxLength)
    {
        NpcHuntStaging? nearest = null;

        for (var e = 0; e < hunt.Entrances.Count; e++)
        {
            if (!IsEntranceUsed(hunt, e))
                continue;

            var waypoints = new List<Vector2i>();
            if (!_npcSquadCoverSystem.TryFindRouteAround(memberUid, grid, memberTile, hunt.Entrances[e].StageTile, avoidTiles, maxLength, waypoints, out var length) ||
                nearest != null && length >= nearest.RouteLength)
                continue;

            nearest = new NpcHuntStaging { EntranceIndex = e, RouteLength = length };
            nearest.Waypoints.AddRange(waypoints);
        }

        return nearest;
    }

    /// <summary>
    ///     Sends a member on along its way to the waiting spot it was given by <see cref="PickFollowers"/>, turn by turn. False
    ///         if it has none.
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
