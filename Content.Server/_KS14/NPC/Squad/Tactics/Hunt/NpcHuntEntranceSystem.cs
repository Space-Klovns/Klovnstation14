using Content.Server._KS14.NPC.Charges;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Utility;
using Content.Shared.Doors.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     Who takes which way into the room a hostile went into: a lead for each way in that somebody can get through, the rest
///         behind them, and those with no way in of their own behind the nearest that somebody has. Room and ways in are in
///         the other half, <c>NpcHuntEntranceSystem.Room.cs</c>.
/// </summary>
public sealed partial class NpcHuntEntranceSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private NpcChargeSystem _npcChargeSystem = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcSquadCoverSystem _npcSquadCoverSystem = default!;
    [Dependency] private NpcSquadOrderSystem _npcSquadOrderSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<AirlockComponent> _airlockQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<NpcSquadMemberComponent> _squadMemberQuery = default!;

    /// <summary>
    ///     The members with no way in yet, while <see cref="AssignEntrances"/> hands them out. Reused.
    /// </summary>
    private readonly List<EntityUid> _freeMembers = new();

    /// <summary>
    ///     Spreads members across the ways in, so that with several they come at it from more than one side at once,
    ///         each the cheapest pairing first. The cost is the walk round the room - a way in a member cannot reach
    ///         without crossing the room is not one it is given: stacking up on the far door by walking past the hostile
    ///         to get there gives the game away - plus how far the way in is from where the hostile should be, weighted
    ///         by <see cref="NpcSquadTacticsSettings.EntranceTargetPreference"/>, so the ways in nearest it are taken
    ///         first.
    ///     <para>
    ///         Doors decide who can lead where. Each way in first gets a lead: a member that can get its door open, by
    ///             hand (it believes it has the access, see <see cref="NpcDoorSystem"/>) or by forcing it with something
    ///             it carries. A door nobody can get through is nobody's to stack up on. Everyone left over - including
    ///             members who can open nothing themselves - stacks up behind whichever lead costs least.
    ///     </para>
    ///     <para>
    ///         Nor is a way in that is a long way round next to another (<see cref="NpcSquadTacticsSettings.MaxDetour"/>).
    ///     </para>
    /// </summary>
    public void AssignEntrances(NpcSquadGroup group, NpcHunt hunt)
    {
        hunt.StagedMembers.Clear();
        hunt.Followers.Clear();

        if (!_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return;

        var costs = BuildEntranceCosts(group, hunt, grid);
        var tooFar = FindDetours(hunt, costs.Routes, costs.Methods, costs.EntranceToTarget, group.Settings);

        PickEntrances(group, hunt, costs, tooFar);
        PickFollowers(group, hunt, grid);
    }

    /// <summary>
    ///     What every member's way round to every way in costs, and how each would get through: worked out once, for
    ///         <see cref="PickEntrances"/> to choose from.
    /// </summary>
    private sealed class EntranceCosts
    {
        /// <summary>
        ///     By member, then way in: the turns of the walk round the room and how long it is. Null if there is no walk.
        /// </summary>
        public required (List<Vector2i> Waypoints, int Length)?[,] Routes;

        public required NpcEntryMethod[,] Methods;

        /// <summary>
        ///     How far in from each way in the hostile should be.
        /// </summary>
        public required float[] EntranceToTarget;

        /// <summary>
        ///     <see cref="EntranceToTarget"/>, counted as extra walking.
        /// </summary>
        public required float[] Costs;

        public required float[] MemberToTarget;
    }

    private EntranceCosts BuildEntranceCosts(NpcSquadGroup group, NpcHunt hunt, Entity<MapGridComponent> grid)
    {
        var gridUid = grid.Owner;

        // Rooms and doorways are what a route round the room must keep off.
        var avoidTiles = GetAvoidTiles(hunt);

        // Every member's way round to every entrance, once: a handful of each, and only when a hunt sets up.
        var routes = new (List<Vector2i> Waypoints, int Length)?[group.Members.Count, hunt.Entrances.Count];

        // How far in from each way in the hostile should be, counted as extra walking.
        var entranceToTarget = new float[hunt.Entrances.Count];
        var entranceCosts = new float[hunt.Entrances.Count];
        for (var e = 0; e < hunt.Entrances.Count; e++)
        {
            if (hunt.Entrances[e].EntryCoordinates.TryDistance(EntityManager, _transformSystem, hunt.PredictedCoordinates, out var toTarget))
            {
                entranceToTarget[e] = toTarget;
                entranceCosts[e] = toTarget * group.Settings.EntranceTargetPreference;
            }
        }

        var memberToTarget = new float[group.Members.Count];

        for (var m = 0; m < group.Members.Count; m++)
        {
            var memberTransform = Transform(group.Members[m]);
            if (memberTransform.GridUid != gridUid)
                continue;

            var memberTile = _mapSystem.TileIndicesFor(grid, memberTransform.Coordinates);
            memberTransform.Coordinates.TryDistance(EntityManager, _transformSystem, hunt.PredictedCoordinates, out memberToTarget[m]);

            for (var e = 0; e < hunt.Entrances.Count; e++)
            {
                var waypoints = new List<Vector2i>();
                if (_npcSquadCoverSystem.TryFindRouteAround(group.Members[m],
                        grid,
                        memberTile,
                        hunt.Entrances[e].StageTile,
                        avoidTiles,
                        group.Settings.MaxStageDistance,
                        waypoints,
                        out var length))
                    routes[m, e] = (waypoints, length);
            }
        }

        // How each member would get through each way in, if at all.
        var methods = new NpcEntryMethod[group.Members.Count, hunt.Entrances.Count];
        for (var m = 0; m < group.Members.Count; m++)
        {
            for (var e = 0; e < hunt.Entrances.Count; e++)
            {
                methods[m, e] = GetEntryMethod(hunt, group.Members[m], hunt.Entrances[e]);
            }
        }

        return new EntranceCosts
        {
            Routes = routes,
            Methods = methods,
            EntranceToTarget = entranceToTarget,
            Costs = entranceCosts,
            MemberToTarget = memberToTarget,
        };
    }

    /// <summary>
    ///     Places the members one at a time, the cheapest pairing first: a lead for each way in that has anyone who can get
    ///         through it, then everyone left stacks up behind the cheapest lead.
    /// </summary>
    private void PickEntrances(NpcSquadGroup group, NpcHunt hunt, EntranceCosts costs, bool[] tooFar)
    {
        _freeMembers.Clear();
        for (var m = 0; m < group.Members.Count; m++)
        {
            if (group.Members[m] != hunt.HeldBackUid)
                _freeMembers.Add(group.Members[m]);
        }

        while (_freeMembers.Count > 0)
        {
            var isLead = TryPickEntrance(group, hunt, costs.Routes, costs.Costs, costs.Methods, tooFar, leadsOnly: true, out var memberIndex, out var entranceIndex);
            if (!isLead && !TryPickEntrance(group, hunt, costs.Routes, costs.Costs, costs.Methods, tooFar, leadsOnly: false, out memberIndex, out entranceIndex))
                break;

            var m = group.Members.IndexOf(_freeMembers[memberIndex]);
            var staging = new NpcHuntStaging
            {
                EntranceIndex = entranceIndex,
                IsLead = isLead,
                Method = isLead ? costs.Methods[m, entranceIndex].Method : NpcBreachMethod.None,
                ToolUid = isLead ? costs.Methods[m, entranceIndex].ToolUid : null,
                RouteLength = costs.Routes[m, entranceIndex]!.Value.Length,
                Detour = Math.Max(costs.Routes[m, entranceIndex]!.Value.Length + costs.EntranceToTarget[entranceIndex] - costs.MemberToTarget[m], 0f),
            };
            staging.Waypoints.AddRange(costs.Routes[m, entranceIndex]!.Value.Waypoints);

            hunt.StagedMembers[_freeMembers[memberIndex]] = staging;
            _freeMembers.RemoveAt(memberIndex);
        }
    }

    /// <summary>
    ///     Which ways in are too far round to use (<see cref="NpcSquadTacticsSettings.MaxDetour"/>): with the nearest one to be
    ///         forced or blown, those more than that much further are a long way round instead of it, and out. Each is as far
    ///         as the shortest walk to the hostile through it, by anybody that can get it open: one nobody can is no nearest,
    ///         and a door only a charge opens counts only when charges are allowed. With the nearest one opened by hand, the
    ///         rest are a flank, however far, and all stay in.
    /// </summary>
    private static bool[] FindDetours(NpcHunt hunt,
        (List<Vector2i> Waypoints, int Length)?[,] routes,
        NpcEntryMethod[,] methods,
        float[] entranceToTarget,
        NpcSquadTacticsSettings settings)
    {
        var entranceCount = hunt.Entrances.Count;
        var walks = new float[entranceCount];
        var nearest = float.MaxValue;
        var nearestBroken = false;
        var tooFar = new bool[entranceCount];

        for (var e = 0; e < entranceCount; e++)
        {
            walks[e] = float.MaxValue;
            var broken = true;

            for (var m = 0; m < routes.GetLength(0); m++)
            {
                if (routes[m, e] is not { } route || !methods[m, e].Usable)
                    continue;

                walks[e] = Math.Min(walks[e], route.Length + entranceToTarget[e]);
                broken &= methods[m, e].Method != NpcBreachMethod.None;
            }

            if (walks[e] >= nearest)
                continue;

            nearest = walks[e];
            nearestBroken = broken;
        }

        if (!nearestBroken)
            return tooFar;

        for (var e = 0; e < entranceCount; e++)
        {
            tooFar[e] = walks[e] < float.MaxValue && walks[e] > nearest + settings.MaxDetour;
        }

        return tooFar;
    }

    /// <summary>
    ///     How <paramref name="memberUid"/> would get through <paramref name="entrance"/>: walk through (no door, or one
    ///         open), open it by hand, or force it with something it carries - or not at all.
    /// </summary>
    private NpcEntryMethod GetEntryMethod(NpcHunt hunt, EntityUid memberUid, NpcHuntEntrance entrance)
    {
        if (entrance.DoorUid is not { } doorUid || _npcDoorSystem.GetDoorAccess(memberUid, doorUid) != NpcDoorAccess.Locked)
            return new NpcEntryMethod(Usable: true, NpcBreachMethod.None, ToolUid: null);

        if (_npcDoorSystem.TryGetBreachTool(memberUid, doorUid, out var toolUid, out var method))
            return new NpcEntryMethod(Usable: true, method, toolUid);

        return hunt.AllowCharges && _npcChargeSystem.TryGetCharge(memberUid, doorUid, out var charge)
            ? new NpcEntryMethod(Usable: true, NpcBreachMethod.Charge, charge.ChargeUid)
            : default;
    }

    /// <summary>
    ///     How one member would get through one way in. See <see cref="GetEntryMethod"/>.
    /// </summary>
    private readonly record struct NpcEntryMethod(bool Usable, NpcBreachMethod Method, EntityUid? ToolUid);

    /// <summary>
    ///     The cheapest pairing, among members still to be placed, with a way in they can reach round the room: the
    ///         walk, plus <paramref name="entranceCosts"/> for the way in. With <paramref name="leadsOnly"/>, a way in
    ///         nobody leads yet, for a member that can get through it; otherwise, a way in somebody already leads,
    ///         for anyone, to stack up behind them.
    /// </summary>
    private bool TryPickEntrance(NpcSquadGroup group,
        NpcHunt hunt,
        (List<Vector2i> Waypoints, int Length)?[,] routes,
        float[] entranceCosts,
        NpcEntryMethod[,] methods,
        bool[] tooFar,
        bool leadsOnly,
        out int memberIndex,
        out int entranceIndex)
    {
        memberIndex = -1;
        entranceIndex = -1;
        var bestCost = float.MaxValue;

        for (var e = 0; e < hunt.Entrances.Count; e++)
        {
            // Everyone placed so far leads, so a way in in use is one with a lead.
            if (tooFar[e] || IsEntranceUsed(hunt, e) == leadsOnly)
                continue;

            for (var f = 0; f < _freeMembers.Count; f++)
            {
                var m = group.Members.IndexOf(_freeMembers[f]);
                if (routes[m, e] is not { } route || leadsOnly && !methods[m, e].Usable)
                    continue;

                var cost = route.Length + entranceCosts[e];
                if (cost >= bestCost)
                    continue;

                bestCost = cost;
                memberIndex = f;
                entranceIndex = e;
            }
        }

        return memberIndex >= 0;
    }

    public static bool IsEntranceUsed(NpcHunt hunt, int entranceIndex)
    {
        foreach (var staging in hunt.StagedMembers.Values)
        {
            if (staging.EntranceIndex == entranceIndex)
                return true;
        }

        return false;
    }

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
}
