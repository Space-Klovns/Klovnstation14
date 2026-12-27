using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     Getting into the room: stacking up outside it, forcing the doors, and going in together.
/// </summary>
/// <remarks>
///     Members with no way into the hunted room of their own, too far from all of them say, come up behind those that have
///         one and wait there until everyone searches. Left to themselves they hold for the squad's threat, which is the room
///         nobody has gone into yet, or with no spot for that, by the nearest wall to where they stand.
/// </remarks>
public sealed partial class NpcHuntSystem
{
    /// <summary>
    ///     How close to a turn on its way round the room a member has to get before it is sent on to the next. A
    ///         little short of arriving, so it rounds the corner instead of stopping at it.
    /// </summary>
    private const float WaypointAdvanceRange = 2f;

    /// <summary>
    ///     How close to a turn a member is sent: it is moved on before getting there anyway.
    /// </summary>
    private const float WaypointOrderRange = 1.5f;

    /// <summary>
    ///     How close to a door a member forcing it is sent: within reach of it, from outside.
    /// </summary>
    private const float BreachOrderRange = 1f;

    /// <summary>
    ///     Members make their way round to their spots outside the room, turn by turn, and wait there. Once everyone is
    ///         in place - or they have waited long enough for anyone who is not - they all go in at once. Returns
    ///         whether they do.
    /// </summary>
    /// <param name="leaderUid">The group's leader, or null when a plan runs this: the first member then stands for them.</param>
    private bool UpdateStage(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        if (TryReassignForDoors(group, leaderUid, hunt))
            return false;

        var everyoneInPlace = true;

        foreach (var memberUid in group.Members)
        {
            if (memberUid == hunt.HeldBackUid)
                continue;

            if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging) || hunt.GridUid is not { } gridUid)
            {
                // Joined since, or no way round to any way in: it searches once the rest go in.
                if (!TryOrderFollower(group, memberUid, hunt))
                    _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);

                continue;
            }

            var entrance = hunt.Entrances[staging.EntranceIndex];
            var memberCoordinates = Transform(memberUid).Coordinates;

            AdvanceStaging(staging, gridUid, memberCoordinates, entrance.StageCoordinates, group.Settings);

            if (staging.NextWaypoint < staging.Waypoints.Count)
            {
                // On the way round: to the next turn, facing on along the way.
                var turnTile = staging.Waypoints[staging.NextWaypoint];
                var onwards = staging.NextWaypoint + 1 < staging.Waypoints.Count
                    ? GetTileCoordinates(gridUid, staging.Waypoints[staging.NextWaypoint + 1]).Position
                    : entrance.StageCoordinates.Position;
                var turnCoordinates = GetTileCoordinates(gridUid, turnTile);

                _npcSquadOrderSystem.SetOrder(memberUid,
                    group.IssuerUid,
                    NpcOrderKind.Stage,
                    turnCoordinates,
                    (onwards - turnCoordinates.Position).ToWorldAngle(),
                    WaypointOrderRange,
                    null,
                    group.Now);

                everyoneInPlace = false;
                continue;
            }

            _npcHuntEntranceSystem.OrderAtEntrance(group, memberUid, entrance, NpcOrderKind.Stage, useEntry: false);

            everyoneInPlace &= NpcCoordinates.IsWithin(memberCoordinates, entrance.StageCoordinates, group.Settings.StageArriveRange, EntityManager, _transformSystem);
        }

        return TryAdvancePhase(hunt,
            done: everyoneInPlace,
            busy: false,
            group.Settings.StageTimeout,
            _npcHuntEntranceSystem.AnyDoorToForce(hunt) ? NpcHuntPhase.Breach : NpcHuntPhase.Entry,
            group.Now);
    }

    /// <summary>
    ///     A lead's door turned out not to open for it after all - it was refused, and now knows the door for a no-go (see
    ///         <see cref="NpcDoorSystem.ReportRefused"/>) - so the ways in are handed out again, once a hunt: a squadmate
    ///         with a tool, or another door, gets a go. If none is near enough to stack up on - the others only reached
    ///         through another room, say - but one can still be got through, they go in and search, each making its own
    ///         way there. Only with no way in left at all does the hunt give up. Returns whether it handed them out
    ///         again.
    /// </summary>
    private bool TryReassignForDoors(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        if (hunt.ReassignedForDoors)
            return false;

        var refused = false;
        foreach (var (memberUid, staging) in hunt.StagedMembers)
        {
            // A lead already inside is through, whatever its door does now.
            if (staging.IsLead &&
                staging.Method == NpcBreachMethod.None &&
                !_npcHuntEntranceSystem.IsInRoom(hunt, memberUid) &&
                hunt.Entrances[staging.EntranceIndex].DoorUid is { } doorUid &&
                _npcDoorSystem.GetDoorAccess(memberUid, doorUid) == NpcDoorAccess.Locked)
            {
                refused = true;
                break;
            }
        }

        if (!refused)
            return false;

        hunt.ReassignedForDoors = true;
        _npcHuntEntranceSystem.AssignEntrances(group, hunt);

        if (hunt.StagedMembers.Count > 0)
            SetPhase(hunt, NpcHuntPhase.Stage, group.Now);
        else if (_npcHuntEntranceSystem.CanAnyoneGetIn(group, hunt))
            SetPhase(hunt, NpcHuntPhase.Search, group.Now);
        else
            ExhaustShutOut(group, leaderUid, hunt);

        return true;
    }

    /// <summary>
    ///     Leads force their doors - each with what it was given, put away again after - while everyone else waits where
    ///         they stand. Once every forced door is open, or they have tried long enough, they all go in. A door part way
    ///         through being forced holds that off: going in would call its lead away from it. Returns whether they do.
    /// </summary>
    private bool UpdateBreach(NpcSquadGroup group, NpcHunt hunt)
    {
        var allForced = true;
        var breaching = false;

        foreach (var memberUid in group.Members)
        {
            if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging))
            {
                TryOrderFollower(group, memberUid, hunt);
                continue;
            }

            var entrance = hunt.Entrances[staging.EntranceIndex];

            if (_npcHuntEntranceSystem.GetDoorToForce(staging, entrance) is { } doorUid)
            {
                breaching |= _npcDoorSystem.IsBreaching(memberUid, doorUid);

                _npcSquadOrderSystem.SetOrder(memberUid,
                    group.IssuerUid,
                    NpcOrderKind.Breach,
                    Transform(doorUid).Coordinates,
                    entrance.LocalFacing,
                    BreachOrderRange,
                    doorUid,
                    group.Now,
                    toolUid: staging.ToolUid);

                allForced = false;
                continue;
            }

            _npcHuntEntranceSystem.OrderAtEntrance(group, memberUid, entrance, NpcOrderKind.Stage, useEntry: false);
        }

        return TryAdvancePhase(hunt, done: allForced, busy: breaching, group.Settings.BreachTimeout, NpcHuntPhase.Entry, group.Now);
    }

    /// <summary>
    ///     Members go in through their own ways in. Once all of them are inside, or have had long enough to be, the
    ///         search starts. Returns whether it does.
    /// </summary>
    /// <param name="leaderUid">The group's leader, or null when a plan runs this: the first member then stands for them.</param>
    private bool UpdateEntry(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        if (TryReassignForDoors(group, leaderUid, hunt))
            return false;

        var everyoneInside = true;
        var breaching = false;

        foreach (var memberUid in group.Members)
        {
            if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging))
            {
                TryOrderFollower(group, memberUid, hunt);
                continue;
            }

            var entrance = hunt.Entrances[staging.EntranceIndex];
            _npcHuntEntranceSystem.OrderAtEntrance(group, memberUid, entrance, NpcOrderKind.Enter, useEntry: true);

            everyoneInside &= _npcHuntEntranceSystem.IsInRoom(hunt, memberUid);

            // Forcing its way in, as steering does on a door nobody was sent to force. A new order would stop it part way.
            breaching |= _npcDoorSystem.IsBreaching(memberUid);
        }

        return TryAdvancePhase(hunt, done: everyoneInside, busy: breaching, group.Settings.EntryTimeout, NpcHuntPhase.Search, group.Now);
    }

    /// <summary>
    ///     Moves a staging member on past every turn it no longer needs: all of them once it is at its waiting spot,
    ///         however it got there, and otherwise every turn up to the furthest one it has got close to. Never back:
    ///         a member that has got ahead of its route - pushed along, or taking its own way - is not sent back to a
    ///         turn behind it.
    /// </summary>
    private void AdvanceStaging(NpcHuntStaging staging,
        EntityUid gridUid,
        EntityCoordinates memberCoordinates,
        EntityCoordinates stageCoordinates,
        NpcSquadTacticsSettings settings)
    {
        if (NpcCoordinates.IsWithin(memberCoordinates, stageCoordinates, settings.StageArriveRange, EntityManager, _transformSystem))
        {
            staging.NextWaypoint = staging.Waypoints.Count;
            return;
        }

        for (var i = staging.Waypoints.Count - 1; i >= staging.NextWaypoint; i--)
        {
            if (!memberCoordinates.TryDistance(EntityManager, _transformSystem, GetTileCoordinates(gridUid, staging.Waypoints[i]), out var toTurn) ||
                toTurn > WaypointAdvanceRange)
                continue;

            staging.NextWaypoint = i + 1;
            return;
        }
    }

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

    /// <summary>
    ///     The centre of <paramref name="tile"/> on <paramref name="gridUid"/>, relative to the grid.
    /// </summary>
    private EntityCoordinates GetTileCoordinates(EntityUid gridUid, Vector2i tile)
    {
        return _npcGridSystem.GetTileCenter(gridUid, tile);
    }
}
