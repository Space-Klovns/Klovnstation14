using System.Numerics;
using Content.Server._KS14.NPC.Charges;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server.Atmos.EntitySystems;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.NPC;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Tag;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Making a way in with a charge. Sites come from <see cref="FindDoorCharge"/> and <see cref="FindWallCharge"/>, and from
///         there on <see cref="RunCharge"/> does not care which: someone sticks a charge on, everyone gets clear, and either the
///         timer runs out or the planter presses the activator.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private NpcChargeSystem _npcChargeSystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    /// <summary>
    ///     How close to its spot a planter has to get, which is a step from what it sticks the charge on and within arm's reach
    ///         of it. Any further and sticking it on never gets started.
    /// </summary>
    private const float PlantOrderRange = 0.5f;

    /// <summary>
    ///     How many walls to look for a way round to, nearest first.
    /// </summary>
    private const int MaxWallCandidates = 6;

    /// <summary>
    ///     How many separate patches of floor outside a room, nearest first, <see cref="TryFindOutsideFromRoom"/> floods out from
    ///         before it gives up.
    /// </summary>
    private const int MaxOutsideChecks = 16;

    /// <summary>
    ///     How many tiles either side of what stands between them and a hostile they can see to look for a wall to blow.
    /// </summary>
    private const int BarrierWallReach = 2;

    /// <summary>
    ///     How far from anything open to space a charge may go off. What is next to it goes as well.
    /// </summary>
    private const int HullClearance = 2;

    /// <summary>
    ///     How near a charge and how far from it a planter may press its activator: out of the blast, and on the wire.
    /// </summary>
    public const float MinStandOff = 2.5f;
    public const float MaxStandOff = 3.5f;

    private const int StandOffSearchSteps = 6;

    /// <summary>
    ///     How far across, in steps from the hostile, a room with no way in can be.
    /// </summary>
    private const int SealedRoomSteps = 24;

    /// <summary>
    ///     How close to its spot a planter counts as there.
    /// </summary>
    private const float StandOffRange = 0.8f;

    private static readonly Vector2i[] ChargeSiteOffsets = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    private readonly Dictionary<Vector2i, int> _floodSteps = new();
    private readonly List<(float DistanceSquared, Vector2i Tile)> _outsideCandidates = new();
    private readonly HashSet<Vector2i> _deadEndTiles = new();
    private readonly Dictionary<Vector2i, int> _farFloodSteps = new();
    private readonly List<(int Steps, Vector2i Room, Vector2i Wall, Vector2i Outside)> _wallCandidates = new();

    /// <summary>
    ///     Within one <see cref="FindWallCharge"/>: for a candidate of <see cref="_wallCandidates"/> that is not a wall, what
    ///         would go, by its tile.
    /// </summary>
    private readonly Dictionary<Vector2i, EntityUid> _barrierTargets = new();

    /// <summary>
    ///     A hunt that cannot get in makes a way in, if it is one to (<see cref="NpcSquadTacticsSettings.HuntCharges"/>) and has
    ///         what it takes. A door before a wall. It tries this the once.
    /// </summary>
    private bool TryStartBlast(NpcSquadGroup group, NpcHunt hunt)
    {
        // A plan's hunt never blasts on its own: the plan has its own charge steps, and nothing runs a blast on its hunt.
        if (hunt.AllowCharges || hunt.BlastTried || !(group.Settings.HuntCharges ? AnyoneHasACharge(group) : AnyCarrierHuntsWithCharges(group)))
            return false;

        hunt.BlastTried = true;

        var plan = new NpcSquadPlan
        {
            TargetUid = hunt.TargetUid ?? EntityUid.Invalid,
            StartedAt = group.Now,
            StepStartedAt = group.Now,
            State = NpcSquadPlanState.Running,
            Hunt = hunt,
            MemberCount = group.Members.Count,
        };

        // Shut out, a charge is all there is left: a wall the long way round is worth walking to, as far as the way to a charge
        //      is worked out at all (see ChargeRoute).
        FindCharges(group, plan, group.Settings, maxWalk: ChargeRouteSteps);

        if (plan.DoorCharge == null && plan.WallCharge == null)
            return false;

        hunt.Blast = plan;
        hunt.BlastAction = plan.DoorCharge != null ? NpcSquadAction.BlowDoor : NpcSquadAction.BlowWall;
        SetPhase(hunt, NpcHuntPhase.Blast, group.Now);
        return true;
    }

    /// <summary>
    ///     The charge goes on, everyone gets clear, and it goes off. Then they go through the hole, and look for what they heard.
    ///         Should it not work, they are shut out after all. Returns whether the way is open.
    /// </summary>
    private bool UpdateBlast(NpcSquadGroup group, NpcHunt hunt)
    {
        var plan = hunt.Blast!;

        // Hostile or no hostile, this is not to be cut short by anything less than one turning up: see OverCombat.
        bool blown;
        using (_npcSquadOrderSystem.GivePlanOrders())
        {
            blown = RunCharge(group, plan, hunt.BlastAction);
        }

        // On a locker: whether or not it went, on with the search, the same update (see NpcSquadTacticsSystem.Lockers.cs).
        if (hunt.BlastLockerUid != null)
        {
            if (!blown && plan.Charge != null)
                return false;

            EndLockerBlast(hunt, group.Now);
            return true;
        }

        if (!blown)
        {
            if (plan.Charge != null)
                return false;

            hunt.Blast = null;
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return false;
        }

        hunt.Blast = null;
        hunt.StartedAt = group.Now; // a whole hunt's time for what is through the hole: see UpdateHunt

        // Out of where they were shut in, and no nearer knowing the room it is in or the ways into that: those are worked out
        //      now, from where they stand, the same as for any hunt.
        if (hunt.SealedIn)
        {
            ClearRoom(hunt);
            PrepareSearch(group, hunt);
            return true;
        }

        if (_npcGridSystem.TryGetGrid(hunt.GridUid, out var huntGrid))
            BuildSearchPoints(group, GetWalker(group, group.LeaderUid), hunt, huntGrid);

        hunt.UnseenTiles.UnionWith(hunt.RoomTiles);
        AssignEntrances(group, hunt);
        SetPhase(hunt, hunt.StagedMembers.Count > 0 ? NpcHuntPhase.Entry : NpcHuntPhase.Search, group.Now);
        return true;
    }

    /// <summary>
    ///     Works out what a charge could do from here. A door is looked at every time, as cheap and liable to change. A wall
    ///         only once a plan: that is a search, and walls stay where they are.
    /// </summary>
    /// <param name="maxWalk">The furthest a wall may be, in steps' walk from whoever carries a charge.</param>
    private void FindCharges(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings, int maxWalk)
    {
        plan.DoorCharge = FindDoorCharge(group, plan);

        // Searched before, and nothing since has spoilt what it found: the planter is still here, still has the charge, and
        //      has not been kept back to watch. Otherwise it is searched again, for somebody else to plant one.
        if (plan.WallSearched && (plan.WallCharge is not { } pick || IsStillGood(group, plan, pick)))
            return;

        plan.WallSearched = true;
        plan.WallCharge = FindWallCharge(group, plan, settings, maxWalk);
    }

    private bool IsStillGood(NpcSquadGroup group, NpcSquadPlan plan, NpcChargePick pick)
    {
        return pick.PlanterUid != plan.WatcherUid &&
            group.Members.Contains(pick.PlanterUid) &&
            !TerminatingOrDeleted(pick.Site.TargetUid) &&
            _npcChargeSystem.TryGetCharge(pick.PlanterUid, pick.Site.TargetUid, out _);
    }

    private bool AnyoneHasACharge(NpcSquadGroup group)
    {
        foreach (var memberUid in group.Members)
        {
            if (CarriesCharge(memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a member carries a charge and is one to blow its way in (<see cref="NpcSquadTacticsSettings.HuntCharges"/>)
    ///         by its own settings. Squad tactics go by the leader's, and breachers sent with others join a squad an ordinary
    ///         elite leads: going by the leader alone, they never blew anything for a hunt, and chose the nearest wall for a plan.
    /// </summary>
    private bool AnyCarrierHuntsWithCharges(NpcSquadGroup group)
    {
        foreach (var memberUid in group.Members)
        {
            if (_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent) &&
                squadMemberComponent.Tactics.HuntCharges &&
                CarriesCharge(memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The settings a wall for <paramref name="carrierUid"/>'s charge is chosen by: its own, if it is there to breach
    ///         (<see cref="NpcSquadTacticsSettings.BreachScoring"/>), whoever leads; otherwise the squad's.
    /// </summary>
    private NpcSquadTacticsSettings GetBreachSettings(EntityUid carrierUid, NpcSquadTacticsSettings settings)
    {
        return _squadMemberQuery.TryComp(carrierUid, out var squadMemberComponent) && squadMemberComponent.Tactics.BreachScoring
            ? squadMemberComponent.Tactics
            : settings;
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/> carries a charge, for anything.
    /// </summary>
    private bool CarriesCharge(EntityUid memberUid)
    {
        return _npcChargeSystem.TryGetCharge(memberUid, null, out _);
    }

    /// <summary>
    ///     A room with no way in at all is no room to anything that goes by its ways in, and it is what a wall charge is for.
    ///         So is one with no way out, with the squad in it.
    /// </summary>
    private void PrepareSealedRoom(NpcSquadGroup group, NpcSquadPlan plan, EntityUid walkerUid, bool foundRoom)
    {
        if (!AnyoneHasACharge(group))
            return;

        var hunt = plan.Hunt!;

        if (!foundRoom && TryPrepareSealedRoom(group, hunt, plan.TargetUid, Transform(plan.TargetUid).Coordinates))
            return;

        if (IsSealedIn(group, walkerUid, hunt.PredictedCoordinates, besideCounts: IsBelievedInAnyLocker(group, hunt)))
            SealIn(hunt, walkerUid);
    }

    /// <summary>
    ///     Has <paramref name="hunt"/> go by the squad being shut in. The ways into the hostile's room are no use to anyone who
    ///         cannot walk to them. The grid is theirs, which is the hostile's too, even with no room found round it.
    /// </summary>
    private void SealIn(NpcHunt hunt, EntityUid walkerUid)
    {
        hunt.SealedIn = true;
        hunt.GridUid = Transform(walkerUid).GridUid;
        hunt.Entrances.Clear();
    }

    /// <summary>
    ///     Whether <paramref name="coordinates"/> is cut off from the squad: walking out from there, through every door, nothing
    ///         gets to a member before the floor runs out. A floor that does not run out is somewhere too big to say, and is
    ///         taken to lead somewhere. What it finds becomes the room.
    /// </summary>
    private bool TryPrepareSealedRoom(NpcSquadGroup group, NpcHunt hunt, EntityUid walkerUid, EntityCoordinates coordinates)
    {
        if (!_npcGridSystem.TryGetGridTile(coordinates, out var grid, out var startTile))
            return false;

        _floodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(walkerUid, grid, startTile, SealedRoomSteps, _floodSteps, stopAtDoors: false);

        foreach (var (tile, steps) in _floodSteps)
        {
            if (steps >= SealedRoomSteps || IsAnyMemberOn(group, grid, tile))
                return false;
        }

        hunt.GridUid = grid.Owner;
        hunt.RoomTiles.UnionWith(_floodSteps.Keys);
        return true;
    }

    /// <summary>
    ///     Whether the squad is cut off from <paramref name="coordinates"/>, the other way round from
    ///         <see cref="TryPrepareSealedRoom"/>: walking out from <paramref name="walkerUid"/>, through every door, the floor runs
    ///         out before it gets there, or the floor beside it, and every member is on that floor. Otherwise one of them
    ///         could still go.
    /// </summary>
    /// <param name="besideCounts">Whether getting beside it will do: for a hostile believed in a locker, whose tile is the
    ///     locker's, which nobody walks onto. Not otherwise: a tile beside it may be the far side of a thin window.</param>
    private bool IsSealedIn(NpcSquadGroup group, EntityUid walkerUid, EntityCoordinates coordinates, bool besideCounts = false)
    {
        var walkerTransform = Transform(walkerUid);

        if (walkerTransform.GridUid is not { } gridUid ||
            _transformSystem.GetGrid(coordinates) != gridUid ||
            !_npcGridSystem.TryGetGrid(gridUid, out var grid))
            return false;

        _floodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(walkerUid, grid, _mapSystem.TileIndicesFor(grid, walkerTransform.Coordinates), SealedRoomSteps, _floodSteps, stopAtDoors: false);

        // There, or right beside it: a hostile in a locker is on a tile nobody walks onto, the locker's.
        var targetTile = _mapSystem.TileIndicesFor(grid, coordinates);
        if (_floodSteps.ContainsKey(targetTile))
            return false;

        if (besideCounts)
        {
            foreach (var offset in ChargeSiteOffsets)
            {
                if (_floodSteps.ContainsKey(targetTile + offset))
                    return false;
            }
        }

        foreach (var steps in _floodSteps.Values)
        {
            if (steps >= SealedRoomSteps)
                return false;
        }

        foreach (var memberUid in group.Members)
        {
            var memberTransform = Transform(memberUid);

            if (memberTransform.GridUid != gridUid || !_floodSteps.ContainsKey(_mapSystem.TileIndicesFor(grid, memberTransform.Coordinates)))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Forgets the room and everything worked out about it, for it to be worked out again.
    /// </summary>
    private static void ClearRoom(NpcHunt hunt)
    {
        hunt.SealedIn = false;
        hunt.RoomTiles.Clear();
        hunt.ThresholdTiles.Clear();
        hunt.UnseenTiles.Clear();
        hunt.Entrances.Clear();
        hunt.SearchPoints.Clear();
        hunt.StagedMembers.Clear();
        hunt.Followers.Clear();
        hunt.Sweeps.Clear();
    }

    /// <summary>
    ///     The nearest floor to the outside of the room that <paramref name="walkerUid"/> can walk to, and how far that is.
    /// </summary>
    private bool TryFindNearestOutside(NpcHunt hunt, EntityUid walkerUid, NpcSquadTacticsSettings settings, out EntityCoordinates coordinates, out int length)
    {
        coordinates = default;
        length = 0;

        if (!_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid) ||
            Transform(walkerUid).GridUid != grid.Owner)
            return false;

        var walkerTile = _mapSystem.TileIndicesFor(grid, Transform(walkerUid).Coordinates);

        FindWallCandidates(hunt, walkerUid, grid, walkerTile, settings.MaxStageDistance);

        var avoidTiles = GetAvoidTiles(hunt);

        var waypoints = new List<Vector2i>();
        var tried = 0;

        foreach (var (_, _, _, outsideTile) in _wallCandidates)
        {
            if (++tried > MaxWallCandidates)
                break;

            waypoints.Clear();
            if (!_npcSquadCoverSystem.TryFindRouteAround(walkerUid, grid, walkerTile, outsideTile, avoidTiles, settings.MaxStageDistance, waypoints, out length))
                continue;

            coordinates = GetTileCoordinates(grid.Owner, outsideTile);
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Floor just outside the room, past one of its walls, nearest <paramref name="walkerUid"/> in a straight line of
    ///         those that lead anywhere (<see cref="LeadsOutFrom"/>): worked out from the room's side, so it does not matter how
    ///         far off the walker is. For <see cref="TryFindNearestOutside"/> to fall back on, which only looks within a walk of
    ///         the walker, and finds a route to what it picks.
    /// </summary>
    private bool TryFindOutsideFromRoom(NpcSquadGroup group, NpcHunt hunt, EntityUid walkerUid, out EntityCoordinates coordinates)
    {
        coordinates = default;

        if (hunt.RoomTiles.Count == 0 || !_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return false;

        var walkerPosition = _transformSystem.GetWorldPosition(walkerUid);
        var worldMatrix = _transformSystem.GetWorldMatrix(grid.Owner);

        _outsideCandidates.Clear();
        foreach (var roomTile in hunt.RoomTiles)
        {
            foreach (var offset in ChargeSiteOffsets)
            {
                var wallTile = roomTile + offset;
                var outsideTile = wallTile + offset;

                if (hunt.RoomTiles.Contains(wallTile) ||
                    hunt.RoomTiles.Contains(outsideTile) ||
                    GetWallOn(grid, outsideTile) != null ||
                    !_mapSystem.TryGetTile(grid.Comp, outsideTile, out var gridTile) ||
                    _turfSystem.IsSpace(gridTile))
                    continue;

                var outsidePosition = Vector2.Transform(_mapSystem.TileCenterToVector(grid, outsideTile), worldMatrix);
                _outsideCandidates.Add(((outsidePosition - walkerPosition).LengthSquared(), outsideTile));
            }
        }

        // Nearest first, and the first that is not a pocket walled in as the room is: nobody could get there to hold it.
        _outsideCandidates.Sort((a, b) => a.DistanceSquared.CompareTo(b.DistanceSquared));

        // A pocket found once is passed over for the rest of its tiles without flooding it again.
        _deadEndTiles.Clear();
        var floods = 0;
        foreach (var (_, outsideTile) in _outsideCandidates)
        {
            if (_deadEndTiles.Contains(outsideTile))
                continue;

            if (++floods > MaxOutsideChecks)
                break;

            if (!LeadsOutFrom(group, walkerUid, grid, outsideTile))
            {
                _deadEndTiles.UnionWith(_floodSteps.Keys);
                continue;
            }

            coordinates = GetTileCoordinates(grid.Owner, outsideTile);
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether floor leads anywhere, as <see cref="TryPrepareSealedRoom"/> judges a room cut off, the other way round:
    ///         walking out from it through every door, it gets to a member, or to more floor than <see cref="SealedRoomSteps"/>,
    ///         which is somewhere too big to say and taken to lead somewhere. A pocket that runs out first leads nowhere.
    /// </summary>
    private bool LeadsOutFrom(NpcSquadGroup group, EntityUid walkerUid, Entity<MapGridComponent> grid, Vector2i tile)
    {
        _floodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(walkerUid, grid, tile, SealedRoomSteps, _floodSteps, stopAtDoors: false);

        foreach (var (floodTile, steps) in _floodSteps)
        {
            if (steps >= SealedRoomSteps || IsAnyMemberOn(group, grid, floodTile))
                return true;
        }

        return false;
    }

    private bool IsAnyMemberOn(NpcSquadGroup group, Entity<MapGridComponent> grid, Vector2i tile)
    {
        foreach (var memberUid in group.Members)
        {
            var transformComponent = Transform(memberUid);

            if (transformComponent.GridUid == grid.Owner && _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates) == tile)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The door of a way in that nobody gets through any other way, if a charge can be put on one.
    /// </summary>
    private NpcChargePick? FindDoorCharge(NpcSquadGroup group, NpcSquadPlan plan)
    {
        var hunt = plan.Hunt!;

        if (!_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return null;

        var gridUid = grid.Owner;

        for (var e = 0; e < hunt.Entrances.Count; e++)
        {
            var entrance = hunt.Entrances[e];

            if (entrance.DoorUid is not { } doorUid ||
                !_doorQuery.TryComp(doorUid, out var doorComponent) ||
                doorComponent.State is DoorState.Open or DoorState.Opening ||
                HoldsBackDanger(doorUid) ||
                !IsShutToThem(plan, e))
                continue;

            var doorCoordinates = Transform(doorUid).Coordinates;
            var doorTile = _mapSystem.TileIndicesFor(grid, doorCoordinates);
            var standCoordinates = GetTileCoordinates(gridUid, doorTile).Offset(-entrance.LocalFacing.ToWorldVec());
            var standTile = _mapSystem.TileIndicesFor(grid, standCoordinates);

            if (IsUnsafeToBlow(hunt, grid, doorTile, standTile, _mapSystem.TileIndicesFor(grid, entrance.EntryCoordinates)))
                continue;

            var site = new NpcChargeSite(doorUid, doorTile, standCoordinates, standTile, entrance.EntryCoordinates, entrance.LocalFacing, IsDoor: true);

            if (TryPickPlanter(group, plan, grid, site, routeLength: 0, out var pick))
                return pick;
        }

        return null;
    }

    /// <summary>
    ///     Whether way in <paramref name="entranceIndex"/> opens for nobody: it has no lead, or one with nothing but a charge, or
    ///         one whose tool has already failed.
    /// </summary>
    private static bool IsShutToThem(NpcSquadPlan plan, int entranceIndex)
    {
        foreach (var staging in plan.Hunt!.StagedMembers.Values)
        {
            if (!staging.IsLead || staging.EntranceIndex != entranceIndex)
                continue;

            if (staging.Method == Doors.NpcBreachMethod.None)
                return false;

            if (staging.Method != Doors.NpcBreachMethod.Charge && (plan.BannedActions & NpcSquadGoap.GetBan(NpcSquadAction.ForceDoor)) == 0x0)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     A wall of the hostile's room with floor the other side that somebody with a charge can walk to, the nearest there is.
    ///         Shut in, a wall of their own, with floor the other side leading to it. With no room to go by, or none of its
    ///         walls any good, what stands between them and a hostile they can see (<see cref="FindBarrierCandidates"/>).
    /// </summary>
    private NpcChargePick? FindWallCharge(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings, int maxWalk)
    {
        var hunt = plan.Hunt!;
        var carrierUid = EntityUid.Invalid;

        // One there to breach, if any carries a charge: the wall is chosen its way (GetBreachSettings).
        foreach (var memberUid in group.Members)
        {
            if (memberUid == plan.WatcherUid || !CarriesCharge(memberUid))
                continue;

            if (!carrierUid.IsValid())
                carrierUid = memberUid;

            if (GetBreachSettings(memberUid, settings).BreachScoring)
            {
                carrierUid = memberUid;
                break;
            }
        }

        var breachSettings = carrierUid.IsValid() ? GetBreachSettings(carrierUid, settings) : settings;

        // A hostile somewhere too big to be a room leaves the hunt with no grid of its own: the one they are all on does.
        if (!carrierUid.IsValid() ||
            !_npcGridSystem.TryGetGrid(hunt.GridUid ?? Transform(carrierUid).GridUid, out var grid) ||
            Transform(carrierUid).GridUid != grid.Owner)
            return null;

        var carrierTile = _mapSystem.TileIndicesFor(grid, Transform(carrierUid).Coordinates);

        _barrierTargets.Clear();

        if (hunt.GridUid != null)
        {
            FindWallCandidates(hunt, carrierUid, grid, carrierTile, maxWalk);

            if (breachSettings.BreachScoring)
                OrderByBreachScore(group, plan, grid, breachSettings);

            if (TryPickWallCandidate(group, plan, grid, carrierUid, carrierTile, maxWalk, out var roomPick))
                return roomPick;
        }

        if (!settings.PlanChargeBarrier || hunt.SealedIn)
            return null;

        FindBarrierCandidates(group, plan, carrierUid, grid, carrierTile, maxWalk);

        if (breachSettings.BreachScoring)
            OrderByBreachScore(group, plan, grid, breachSettings);

        if (!TryPickWallCandidate(group, plan, grid, carrierUid, carrierTile, maxWalk, out var barrierPick))
            return null;

        // Through the barrier is the way in from now on, and the hunt goes by this grid.
        hunt.GridUid ??= grid.Owner;
        return barrierPick;
    }

    /// <summary>
    ///     The nearest of <see cref="_wallCandidates"/> that is safe to blow, that the carrier can walk to, and that somebody
    ///         has a charge for. What goes is the wall on the tile, or for one in <see cref="_barrierTargets"/>, what is there.
    /// </summary>
    private bool TryPickWallCandidate(NpcSquadGroup group,
        NpcSquadPlan plan,
        Entity<MapGridComponent> grid,
        EntityUid carrierUid,
        Vector2i carrierTile,
        int maxWalk,
        out NpcChargePick pick)
    {
        pick = default;

        var hunt = plan.Hunt!;
        var avoidTiles = GetAvoidTiles(hunt);

        var waypoints = new List<Vector2i>();
        var tried = 0;

        foreach (var (_, roomTile, wallTile, outsideTile) in _wallCandidates)
        {
            var targetUid = _barrierTargets.TryGetValue(wallTile, out var barrierUid) ? barrierUid : GetWallOn(grid, wallTile);

            if (targetUid is not { } wallUid || IsUnsafeToBlow(hunt, grid, wallTile, outsideTile, roomTile))
                continue;

            if (++tried > MaxWallCandidates)
                break;

            waypoints.Clear();
            if (!_npcSquadCoverSystem.TryFindRouteAround(carrierUid, grid, carrierTile, outsideTile, avoidTiles, maxWalk, waypoints, out var length))
                continue;

            var facing = ((Vector2) (roomTile - outsideTile)).ToWorldAngle();
            var site = new NpcChargeSite(wallUid,
                wallTile,
                GetTileCoordinates(grid.Owner, outsideTile),
                outsideTile,
                GetTileCoordinates(grid.Owner, roomTile),
                facing,
                IsDoor: false);

            if (TryPickPlanter(group, plan, grid, site, length, out pick))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     What stands between a member and the hostile it can see, for a charge: what the first shot at it would hit, should a
    ///         charge go on that, and the walls either side of it along the barrier, which is where a breaching charge goes
    ///         that will not go on glass. Each with floor this side the carrier can walk to, and floor the other side that
    ///         leads to the hostile. Fills <see cref="_wallCandidates"/> as <see cref="FindWallCandidates"/> does, the far side
    ///         standing for the room, nearest the carrier first.
    /// </summary>
    /// <remarks>
    ///     For a hostile behind glass somewhere too big or too open to be taken for a room: the room's walls are all there is
    ///         otherwise, and with no room there are none.
    /// </remarks>
    private void FindBarrierCandidates(NpcSquadGroup group, NpcSquadPlan plan, EntityUid carrierUid, Entity<MapGridComponent> grid, Vector2i carrierTile, int maxWalk)
    {
        _wallCandidates.Clear();

        if (TerminatingOrDeleted(plan.TargetUid) || Transform(plan.TargetUid).GridUid != grid.Owner)
            return;

        var targetMapCoordinates = _transformSystem.GetMapCoordinates(plan.TargetUid);
        var targetTile = _mapSystem.TileIndicesFor(grid, Transform(plan.TargetUid).Coordinates);

        _floodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(carrierUid, grid, carrierTile, maxWalk, _floodSteps, stopAtDoors: false);

        _farFloodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(carrierUid, grid, targetTile, maxWalk, _farFloodSteps, stopAtDoors: false);

        foreach (var memberUid in group.Members)
        {
            if (!_npcPerceptionSystem.TryGetContact(memberUid, plan.TargetUid, out var contact) ||
                contact.State != NpcContactState.Visible ||
                Transform(memberUid).GridUid != grid.Owner)
                continue;

            if (!_npcLineOfFireSystem.TryGetFirstHit(_transformSystem.GetMapCoordinates(memberUid), targetMapCoordinates, _npcLineOfFireSystem.GetShotMask(memberUid), out var hit) ||
                hit.HitEntity == plan.TargetUid)
                continue;

            var hitTransform = Transform(hit.HitEntity);
            if (!hitTransform.Anchored || hitTransform.GridUid != grid.Owner)
                continue;

            var barrierTile = _mapSystem.TileIndicesFor(grid, hitTransform.Coordinates);

            // Across the barrier, the way the hostile is from the member, and along it either side.
            var delta = targetTile - _mapSystem.TileIndicesFor(grid, Transform(memberUid).Coordinates);
            var across = Math.Abs(delta.X) >= Math.Abs(delta.Y) ? new Vector2i(Math.Sign(delta.X), 0) : new Vector2i(0, Math.Sign(delta.Y));
            var along = new Vector2i(Math.Abs(across.Y), Math.Abs(across.X));

            if (across == Vector2i.Zero)
                continue;

            // The barrier itself, then a tile either side, then two.
            for (var i = 0; i <= BarrierWallReach * 2; i++)
            {
                var offset = (i + 1) / 2 * (i % 2 == 0 ? -1 : 1);
                var wallTile = barrierTile + along * offset;
                var nearTile = wallTile - across;
                var farTile = wallTile + across;

                if (_floodSteps.ContainsKey(wallTile) ||
                    _floodSteps.ContainsKey(farTile) ||
                    !_floodSteps.TryGetValue(nearTile, out var steps) ||
                    !_farFloodSteps.ContainsKey(farTile) ||
                    IsWallCandidate(wallTile))
                    continue;

                // On the barrier itself, what the shot hit, should a charge go on it. Anywhere else, a wall or nothing.
                if (offset == 0 && !_doorQuery.HasComp(hit.HitEntity) && TryGetBreakThreshold(hit.HitEntity, out _))
                    _barrierTargets[wallTile] = hit.HitEntity;

                _wallCandidates.Add((steps, farTile, wallTile, nearTile));
            }
        }

        _wallCandidates.Sort((a, b) => a.Steps.CompareTo(b.Steps));
    }

    private bool IsWallCandidate(Vector2i wallTile)
    {
        foreach (var candidate in _wallCandidates)
        {
            if (candidate.Wall == wallTile)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Every wall one thick between the room and floor <paramref name="walkerUid"/> can get to, nearest first. Goes by walking
    ///         distance, near enough, through doors and the room as well: the real way round is only worked out for those
    ///         that make the cut.
    ///     <para>
    ///         Shut in themselves (<see cref="NpcHunt.SealedIn"/>), it is the other way about: walls of the floor they are on with
    ///             floor the other side that leads to the hostile, nearest it first.
    ///     </para>
    /// </summary>
    private void FindWallCandidates(NpcHunt hunt, EntityUid walkerUid, Entity<MapGridComponent> grid, Vector2i walkerTile, int maxWalk)
    {
        _floodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(walkerUid, grid, walkerTile, maxWalk, _floodSteps, stopAtDoors: false);

        _wallCandidates.Clear();

        if (hunt.SealedIn)
        {
            FindWallsOut(hunt, walkerUid, grid, maxWalk);
            _wallCandidates.Sort((a, b) => a.Steps.CompareTo(b.Steps));
            return;
        }

        foreach (var roomTile in hunt.RoomTiles)
        {
            foreach (var offset in ChargeSiteOffsets)
            {
                var wallTile = roomTile + offset;
                var outsideTile = wallTile + offset;

                if (hunt.RoomTiles.Contains(wallTile) ||
                    hunt.ThresholdTiles.Contains(wallTile) ||
                    hunt.RoomTiles.Contains(outsideTile) ||
                    hunt.ThresholdTiles.Contains(outsideTile) ||
                    _floodSteps.ContainsKey(wallTile) ||
                    !_floodSteps.TryGetValue(outsideTile, out var steps))
                    continue;

                _wallCandidates.Add((steps, roomTile, wallTile, outsideTile));
            }
        }

        _wallCandidates.Sort((a, b) => a.Steps.CompareTo(b.Steps));
    }

    /// <summary>
    ///     For <see cref="FindWallCandidates"/> shut in: <see cref="_floodSteps"/> holds the floor they are on. The far side of a wall
    ///         is where they go through to, and this side is where the charge goes on from.
    /// </summary>
    private void FindWallsOut(NpcHunt hunt, EntityUid walkerUid, Entity<MapGridComponent> grid, int maxWalk)
    {
        _farFloodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(walkerUid,
            grid,
            _mapSystem.TileIndicesFor(grid, hunt.PredictedCoordinates),
            maxWalk,
            _farFloodSteps,
            stopAtDoors: false);

        foreach (var (insideTile, insideSteps) in _floodSteps)
        {
            foreach (var offset in ChargeSiteOffsets)
            {
                var wallTile = insideTile + offset;
                var farTile = wallTile + offset;

                if (_floodSteps.ContainsKey(wallTile) ||
                    _farFloodSteps.ContainsKey(wallTile) ||
                    _floodSteps.ContainsKey(farTile) ||
                    !_farFloodSteps.TryGetValue(farTile, out var farSteps))
                    continue;

                _wallCandidates.Add((insideSteps + farSteps, farTile, wallTile, insideTile));
            }
        }
    }

    /// <summary>
    ///     The wall on <paramref name="tile"/>, if there is one a charge can break, and nothing there that is a door. Going by
    ///         what it is and not just that it is in the way: a window, a machine or a grille is no wall.
    /// </summary>
    private EntityUid? GetWallOn(Entity<MapGridComponent> grid, Vector2i tile)
    {
        EntityUid? wallUid = null;

        var anchoredEnumerator = _mapSystem.GetAnchoredEntities(grid, grid.Comp, tile);
        while (anchoredEnumerator.MoveNext(out var anchoredUid))
        {
            if (_doorQuery.HasComp(anchoredUid.Value))
                return null;

            if (!_tagSystem.HasTag(anchoredUid.Value, WallTag))
                continue;

            if (!TryGetBreakThreshold(anchoredUid.Value, out _))
                return null;

            wallUid ??= anchoredUid.Value;
        }

        return wallUid;
    }

    /// <summary>
    ///     Whether a blast at <paramref name="tile"/> could open the station up to what is outside it, or let in what is either
    ///         side of it.
    /// </summary>
    /// <remarks>
    ///     Outside is whatever the map's atmosphere is, as atmos has it (<see cref="AtmosphereSystem.GetGridTileMixture"/>).
    ///         Off a station in space that is vacuum, and a hole to it is never made. On a planet with air it can be fit to breathe, and a hole to it is no worse than a
    ///         door, as long as there is enough of it (<see cref="NpcSquadTacticsSettings.PlanChargeMinPressure"/>).
    /// </remarks>
    private bool IsUnsafeToBlow(NpcHunt hunt, Entity<MapGridComponent> grid, Vector2i tile, Vector2i oneSide, Vector2i otherSide)
    {
        var minPressure = hunt.Settings.PlanChargeMinPressure;

        // The outside is the same all round, so one look at it does for every tile of it nearby.
        if (FindOutsideNear(grid, tile) is { } outsideTile &&
            (_atmosphereSystem.IsGridTileSpace(grid.Owner, outsideTile) || IsThin(grid, outsideTile, minPressure)))
            return true;

        return IsThin(grid, oneSide, minPressure) || IsThin(grid, otherSide, minPressure);
    }

    /// <summary>
    ///     A tile within <see cref="HullClearance"/> of <paramref name="tile"/> with no floor, if there is one.
    /// </summary>
    private Vector2i? FindOutsideNear(Entity<MapGridComponent> grid, Vector2i tile)
    {
        for (var x = -HullClearance; x <= HullClearance; x++)
        {
            for (var y = -HullClearance; y <= HullClearance; y++)
            {
                var nearTile = tile + new Vector2i(x, y);

                if (!_mapSystem.TryGetTile(grid.Comp, nearTile, out var gridTile) || _turfSystem.IsSpace(gridTile))
                    return nearTile;
            }
        }

        return null;
    }

    /// <summary>
    ///     Whether there is too little air on <paramref name="tile"/>. None at all counts as too little.
    /// </summary>
    private bool IsThin(Entity<MapGridComponent> grid, Vector2i tile, float minPressure)
    {
        if (minPressure <= 0f)
            return false;

        return _atmosphereSystem.GetGridTileMixture(grid.Owner, tile) is not { } mixture || mixture.Pressure < minPressure;
    }

    /// <summary>
    ///     Finds who should put a charge on <paramref name="site"/>. Wired over timed, whoever carries it. A wired charge needs
    ///         somewhere to stand off from within reach of its wire, or it is no good here.
    /// </summary>
    /// <param name="outsideRoom">Whether to set a wired one off from outside the hostile's room, as for a way into it. Not for
    ///     a locker in the room.</param>
    private bool TryPickPlanter(NpcSquadGroup group, NpcSquadPlan plan, Entity<MapGridComponent> grid, NpcChargeSite site, int routeLength, out NpcChargePick pick, bool outsideRoom = true)
    {
        pick = default;
        var found = false;

        foreach (var memberUid in group.Members)
        {
            if (memberUid == plan.WatcherUid || !_npcChargeSystem.TryGetCharge(memberUid, site.TargetUid, out var charge))
                continue;

            if (charge.Method == NpcChargeMethod.Timed)
            {
                if (found)
                    continue;

                pick = new NpcChargePick(site, memberUid, charge, site.StandCoordinates, routeLength);
                found = true;
                continue;
            }

            if (!TryFindStandOff(memberUid, grid, site, plan.Hunt!, _npcChargeSystem.GetWireReach(charge.ActivatorUid), out var standOffCoordinates, outsideRoom: outsideRoom))
                continue;

            pick = new NpcChargePick(site, memberUid, charge, standOffCoordinates, routeLength);
            return true;
        }

        return found;
    }

    /// <summary>
    ///     Floor outside the room, far enough from <paramref name="site"/> to be out of the blast and near enough to be on the
    ///         wire. Round a corner from it if there is such a place, and otherwise the shortest walk.
    /// </summary>
    /// <param name="wireReach">How far the wire reaches. The walk there has to fit on it, not just the straight line: a wire
    ///     round a corner runs round it, and a planter sent further is held back by its own wire, short of the spot and in the
    ///     blast, and never sets it off.</param>
    /// <param name="outsideRoom">Whether it has to be outside the room, as for a way into it.</param>
    private bool TryFindStandOff(EntityUid memberUid, Entity<MapGridComponent> grid, NpcChargeSite site, NpcHunt hunt, float wireReach, out EntityCoordinates coordinates, bool outsideRoom = true)
    {
        coordinates = default;

        _floodSteps.Clear();
        _npcSquadCoverSystem.FloodTiles(memberUid, grid, site.StandTile, StandOffSearchSteps, _floodSteps);

        var standMapCoordinates = _transformSystem.ToMapCoordinates(site.StandCoordinates);
        var bestSteps = int.MaxValue;
        var bestHidden = false;
        var found = false;

        foreach (var (tile, steps) in _floodSteps)
        {
            if (outsideRoom && (hunt.RoomTiles.Contains(tile) || hunt.ThresholdTiles.Contains(tile)))
                continue;

            var distance = ((Vector2) (tile - site.Tile)).Length();
            if (distance < MinStandOff || distance > MaxStandOff)
                continue;

            // A step from the charge to the spot in front of it, then the walk on from there, which is never shorter than the wire's way.
            if ((1 + steps) * grid.Comp.TileSize > wireReach)
                continue;

            var tileCoordinates = GetTileCoordinates(grid, tile);
            var hidden = !_npcLineOfSightSystem.InLineOfSight(standMapCoordinates, _transformSystem.ToMapCoordinates(tileCoordinates), MaxStandOff + 1f);

            if (found && (bestHidden && !hidden || bestHidden == hidden && steps >= bestSteps))
                continue;

            coordinates = tileCoordinates;
            bestSteps = steps;
            bestHidden = hidden;
            found = true;
        }

        return found;
    }

    /// <summary>
    ///     One member sticks a charge on, the rest get clear of it, and it goes off. Returns whether it has done its job.
    ///         A phase that finishes falls through to the next in this same call.
    /// </summary>
    private bool RunCharge(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        if (plan.Charge == null)
        {
            if ((action == NpcSquadAction.BlowDoor ? plan.DoorCharge : plan.WallCharge) is not { } chosen)
            {
                FailCharge(group, plan, action);
                return false;
            }

            plan.Charge = new NpcSquadCharge
            {
                Pick = chosen,
                Settings = group.Settings,
                ProgressCoordinates = _transformSystem.GetMoverCoordinates(chosen.PlanterUid),
                ProgressAt = group.Now,
            };
        }

        var charge = plan.Charge;

        if (charge.Phase == NpcSquadChargePhase.Planting && !RunChargePlanting(group, plan, charge, action))
            return false;

        if (charge.Phase == NpcSquadChargePhase.Clearing && !RunChargeClearing(group, plan, charge, action))
            return false;

        return RunChargeBlasted(group, plan, charge, action);
    }

    /// <summary>
    ///     The planter goes and sticks the charge on. Returns whether it has, to go on to the next phase.
    /// </summary>
    private bool RunChargePlanting(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge, NpcSquadAction action)
    {
        var pick = charge.Pick;

        if (_npcChargeSystem.IsPlanted(pick.Charge.ChargeUid, pick.Site.TargetUid))
        {
            charge.Phase = NpcSquadChargePhase.Clearing;
            charge.PlantedAt = group.Now;
            charge.ProgressAt = group.Now;
            return true;
        }

        if (TerminatingOrDeleted(pick.Charge.ChargeUid) ||
            TerminatingOrDeleted(pick.Site.TargetUid) ||
            !group.Members.Contains(pick.PlanterUid) ||
            !IsPlanterGettingThere(group, charge, plan.Hunt!))
        {
            FailCharge(group, plan, action);
            return false;
        }

        GiveOrdersWhilePlanting(group, plan, charge);
        return false;
    }

    /// <summary>
    ///     Everyone gets clear, and the planter sets it off. Returns whether it has gone off, to go on to the next phase.
    /// </summary>
    private bool RunChargeClearing(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge, NpcSquadAction action)
    {
        // Queued for deletion is gone off too: that is how it goes, at the end of the tick it was set off in. Pressing it let go of
        //      the wire, and in between it would look like a cut wire on a charge still there.
        if (TerminatingOrDeleted(charge.Pick.Charge.ChargeUid) || EntityManager.IsQueuedForDeletion(charge.Pick.Charge.ChargeUid))
        {
            charge.Phase = NpcSquadChargePhase.Blasted;
            charge.BlastedAt = group.Now;
            RememberBreach(charge.Pick.Site, group.Now);
            return true;
        }

        if (IsChargeLost(group, charge))
        {
            FailCharge(group, plan, action);
            return false;
        }

        GiveOrdersWhileClearing(group, plan, charge);
        return false;
    }

    /// <summary>
    ///     Looks at what the blast did, once the dust has settled. Returns whether it opened the way.
    /// </summary>
    private bool RunChargeBlasted(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge, NpcSquadAction action)
    {
        if (group.Now - charge.BlastedAt < group.Settings.BlastTime)
        {
            // Gone off, so nothing left to press: the planter waits with the rest, rather than press a spent activator again.
            if (group.Members.Contains(charge.Pick.PlanterUid))
                HoldStill(group, charge.Pick.PlanterUid, charge.Pick.Site.Tile, plan.Hunt!);

            return false;
        }

        if (!TerminatingOrDeleted(charge.Pick.Site.TargetUid))
        {
            FailCharge(group, plan, action);
            return false;
        }

        FinishCharge(group, plan, charge);
        return true;
    }

    /// <summary>
    ///     Whether a charge that is on will not now go off: its wire has gone, nobody is left to press it, its planter has got
    ///         nowhere for too long (<see cref="IsPlanterGettingClear"/>), or, timed, it is overdue.
    /// </summary>
    private bool IsChargeLost(NpcSquadGroup group, NpcSquadCharge charge)
    {
        var pick = charge.Pick;

        if (pick.Charge.ActivatorUid is not { } activatorUid)
            return group.Now - charge.PlantedAt >= pick.Charge.Fuse + group.Settings.ChargeOverdue;

        return !group.Members.Contains(pick.PlanterUid) ||
            !_npcChargeSystem.IsWireIntact(pick.Charge.ChargeUid, activatorUid) ||
            !IsPlanterGettingClear(group, charge);
    }

    private void GiveOrdersWhilePlanting(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge)
    {
        var pick = charge.Pick;
        var site = pick.Site;
        var hunt = plan.Hunt!;
        var planterSteps = TracePlanterRoute(charge);

        foreach (var memberUid in group.Members)
        {
            if (memberUid == pick.PlanterUid)
            {
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.PlantCharge, site.StandCoordinates, site.LocalFacing, PlantOrderRange, site.TargetUid, group.Now, toolUid: pick.Charge.ChargeUid);
                continue;
            }

            // Not for a locker, which is in the room with them: nobody goes back out to stand at the door.
            if (hunt.BlastLockerUid == null && TryOrderAtEntrance(group, memberUid, hunt, NpcOrderKind.Stage, useEntry: false))
                continue;

            if (memberUid == plan.WatcherUid)
                continue;

            OrderChargeFollower(group, memberUid, charge, hunt, planterSteps);
        }
    }

    private void GiveOrdersWhileClearing(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge)
    {
        var pick = charge.Pick;
        var site = pick.Site;
        var hunt = plan.Hunt!;
        var settings = charge.Settings;
        var chargeCoordinates = GetTileCoordinates(hunt.GridUid!.Value, site.Tile);
        var everyoneClear = true;
        RefreshChargeRoute(charge, hunt, group.Now);

        foreach (var memberUid in group.Members)
        {
            if (memberUid == pick.PlanterUid && pick.Charge.ActivatorUid != null)
                continue;

            var nearCharge = Transform(memberUid).Coordinates.TryDistance(EntityManager, _transformSystem, chargeCoordinates, out var distance) &&
                distance < settings.ChargeDangerRange;

            // Coming along: to the edge of the blast, on its side. Still on its way round, it goes on, and does not stop wherever it
            //      was when the charge went on, to be left behind when the rest go in. In the blast, it goes back the way it came:
            //      cover of its own could be anywhere out of sight of the charge, through the blast and onto the very spot the
            //      planter sets it off from, which then never gets there.
            if (IsFollowingCharge(memberUid, plan, hunt) &&
                (nearCharge || !HasComeAlong(charge, memberUid)) &&
                TryGetFollowSpot(memberUid, group.IssuerUid, charge, out var followCoordinates, out _))
            {
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Stage, followCoordinates, site.LocalFacing, NpcSquadOrderSystem.OrderRange, null, group.Now);

                if (nearCharge)
                    everyoneClear &= !InSightOfChargeSite(memberUid, site, settings);

                continue;
            }

            if (!nearCharge)
            {
                HoldStill(group, memberUid, site.Tile, hunt);
                continue;
            }

            // Out of sight of the floor in front of it. Of the charge itself would do for nobody: nothing can see into a wall.
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.TakeCover, site.StandCoordinates, Angle.Zero, settings.CoverOrderRange, null, group.Now);
            everyoneClear &= !InSightOfChargeSite(memberUid, site, settings);
        }

        if (pick.Charge.ActivatorUid is not { } activatorUid)
            return;

        var planterCoordinates = Transform(pick.PlanterUid).Coordinates;
        var inPlace = NpcCoordinates.IsWithin(planterCoordinates, pick.StandOffCoordinates, StandOffRange, EntityManager, _transformSystem);
        var facing = (chargeCoordinates.Position - pick.StandOffCoordinates.Position).ToWorldAngle();

        // Done waiting for it to get to its spot - but never while it is in the blast itself. Left there, the charge is lost.
        var planterClear = inPlace ||
            (planterCoordinates.TryDistance(EntityManager, _transformSystem, chargeCoordinates, out var fromCharge) &&
             (fromCharge >= settings.ChargeDangerRange || !InSightOfChargeSite(pick.PlanterUid, site, settings)));

        var sincePlanted = group.Now - charge.PlantedAt;
        var inPlaceAndSafe = inPlace && (everyoneClear || sincePlanted >= settings.ClearingTime);
        var clearAndPatient = planterClear && sincePlanted >= settings.ClearingTime + settings.ClearingTime / 2;

        if (inPlaceAndSafe || clearAndPatient)
            _npcSquadOrderSystem.SetOrder(pick.PlanterUid, group.IssuerUid, NpcOrderKind.Detonate, planterCoordinates, facing, NpcSquadOrderSystem.OrderRange, null, group.Now, toolUid: activatorUid);
        else
            _npcSquadOrderSystem.SetOrder(pick.PlanterUid, group.IssuerUid, NpcOrderKind.Stage, pick.StandOffCoordinates, facing, StandOffRange, null, group.Now);
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/> can see the floor in front of a charge, within its blast: is in the blast itself.
    /// </summary>
    private bool InSightOfChargeSite(EntityUid memberUid, NpcChargeSite site, NpcSquadTacticsSettings settings)
    {
        return _npcLineOfSightSystem.InLineOfSight(_transformSystem.GetMapCoordinates(memberUid), _transformSystem.ToMapCoordinates(site.StandCoordinates), settings.ChargeDangerRange);
    }

    /// <summary>
    ///     Far enough from what is going on: stays where it is, facing it.
    /// </summary>
    private void HoldStill(NpcSquadGroup group, EntityUid memberUid, Vector2i tile, NpcHunt hunt)
    {
        _npcSquadOrderSystem.OrderWatchToward(memberUid, group.IssuerUid, _transformSystem.ToMapCoordinates(GetTileCoordinates(hunt.GridUid!.Value, tile)), group.Now);
    }

    /// <summary>
    ///     A charge that did not work. A squad plan tries something else; a hunt's blast is tried once, and its hunt takes it
    ///         from there (<see cref="UpdateBlast"/>).
    /// </summary>
    private void FailCharge(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        ReleaseCharge(plan);

        if (plan.Hunt?.Blast != plan)
            FailPlanStep(group, plan, action);
    }

    /// <summary>
    ///     Done with a charge, however that came about: the planter lets go of the wire, and the charge stays where it is.
    ///         A plan or hunt that ends with one on still has to, or the planter walks off tied to a wall.
    /// </summary>
    private void ReleaseCharge(NpcSquadPlan plan)
    {
        if (plan.Charge?.Pick.Charge.ActivatorUid is { } activatorUid)
            _npcChargeSystem.LetGoOfWire(activatorUid);

        plan.Charge = null;
    }

    /// <summary>
    ///     The blast did its job. Anything inside close enough is in no state to fight, and a hole in a wall is a way in like any
    ///         other from here on. Everyone is near enough to go straight in, while the dust is up.
    /// </summary>
    private void FinishCharge(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge)
    {
        var hunt = plan.Hunt!;
        var site = charge.Pick.Site;

        if (!TerminatingOrDeleted(plan.TargetUid) &&
            NpcCoordinates.IsWithin(_transformSystem.GetMoverCoordinates(plan.TargetUid), GetTileCoordinates(hunt.GridUid!.Value, site.Tile), group.Settings.PlanChargeBlastRange, EntityManager, _transformSystem))
            plan.Softened = true;

        // Whatever was in the way is gone, and nothing should go asking it whether it opens.
        for (var e = 0; e < hunt.Entrances.Count; e++)
        {
            if (hunt.Entrances[e].DoorUid == site.TargetUid)
                hunt.Entrances[e] = hunt.Entrances[e] with { DoorUid = null };
        }

        if (!site.IsDoor)
        {
            hunt.ThresholdTiles.Add(site.Tile);
            hunt.Entrances.Add(new NpcHuntEntrance(site.StandCoordinates, site.InsideCoordinates, site.StandTile, site.LocalFacing, null));
            AssignEntrancesAndWatcher(group, plan, hunt);
        }

        plan.Stacked = true;
        plan.Charge = null;
    }
}
