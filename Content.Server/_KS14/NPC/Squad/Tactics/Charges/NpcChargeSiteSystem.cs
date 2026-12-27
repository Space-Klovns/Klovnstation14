using System.Numerics;
using Content.Server._KS14.NPC.Charges;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Server._KS14.NPC.Utility;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.NPC;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Tag;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Squad.Tactics.Charges;

/// <summary>
///     Where a charge can go: the doors, walls, barriers and lockers that would make a way in, who can put one on and set it
///         off from where, whether a room is sealed, and where charges have gone off lately.
///         <see cref="NpcSquadTacticsSystem"/> says when to look, and puts what is found to use.
/// </summary>
public sealed partial class NpcChargeSiteSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private NpcChargeSystem _npcChargeSystem = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcSquadCoverSystem _npcSquadCoverSystem = default!;
    [Dependency] private NpcSquadKitSystem _npcSquadKitSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<NpcSquadMemberComponent> _squadMemberQuery = default!;

    /// <summary>
    ///     How near a charge and how far from it a planter may press its activator: out of the blast, and on the wire.
    /// </summary>
    public const float MinStandOff = 2.5f;
    public const float MaxStandOff = 3.5f;

    private const int StandOffSearchSteps = 6;

    /// <summary>
    ///     How far from anything open to space a charge may go off. What is next to it goes as well.
    /// </summary>
    private const int HullClearance = 2;

    /// <summary>
    ///     How far, in steps' walk, a member with a charge may be from a locker to be the one to put it on.
    /// </summary>
    private const int LockerChargeWalk = 16;

    internal static readonly Vector2i[] ChargeSiteOffsets = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    private readonly Dictionary<Vector2i, int> _floodSteps = new();

    /// <summary>
    ///     Works out what a charge could do from here. A door is looked at every time, as cheap and liable to change. A wall
    ///         only once a plan: that is a search, and walls stay where they are.
    /// </summary>
    /// <param name="maxWalk">The furthest a wall may be, in steps' walk from whoever carries a charge.</param>
    public void FindCharges(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings, int maxWalk)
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
                _npcDoorSystem.HoldsBackDanger(doorUid) ||
                !IsShutToThem(plan, e))
                continue;

            var doorCoordinates = Transform(doorUid).Coordinates;
            var doorTile = _mapSystem.TileIndicesFor(grid, doorCoordinates);
            var standCoordinates = _npcGridSystem.GetTileCenter(gridUid, doorTile).Offset(-entrance.LocalFacing.ToWorldVec());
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
    ///     Who puts a charge on <paramref name="lockerUid"/>, and from where: the floor beside it nearest the walk of the first
    ///         member that has one that sticks to it. Not a locker where the blast would let the air out.
    /// </summary>
    public NpcChargePick? FindLockerCharge(NpcSquadGroup group, NpcSquadPlan plan, EntityUid lockerUid)
    {
        var hunt = plan.Hunt!;
        var lockerTransform = Transform(lockerUid);

        if (!_npcGridSystem.TryGetGrid(lockerTransform.GridUid, out var grid) || hunt.GridUid != grid.Owner)
            return null;

        var lockerTile = _mapSystem.TileIndicesFor(grid, lockerTransform.Coordinates);

        foreach (var memberUid in group.Members)
        {
            if (!_npcChargeSystem.TryGetCharge(memberUid, lockerUid, out _))
                continue;

            var memberTransform = Transform(memberUid);
            if (memberTransform.GridUid != grid.Owner)
                continue;

            _floodSteps.Clear();
            _npcSquadCoverSystem.FloodTiles(memberUid, grid, _mapSystem.TileIndicesFor(grid, memberTransform.Coordinates), LockerChargeWalk, _floodSteps, stopAtDoors: false);

            if (!TryGetLockerStandTile(lockerTile, out var standTile, out var steps))
                continue;

            // Not by the hull, nor with thin air where it stands. Not the far side, as for a wall: a locker is no barrier
            //      between two rooms, and behind it is mostly a wall, which has no air of its own to measure.
            if (IsUnsafeToBlow(hunt, grid, lockerTile, standTile, standTile))
                continue;

            var site = new NpcChargeSite(lockerUid,
                lockerTile,
                _npcGridSystem.GetTileCenter(grid.Owner, standTile),
                standTile,
                lockerTransform.Coordinates,
                ((Vector2) (lockerTile - standTile)).ToWorldAngle(),
                IsDoor: true);

            // In the room with it, more than likely: anywhere out of the blast is as good to set it off from.
            if (TryPickPlanter(group, plan, grid, site, routeLength: steps, out var pick, outsideRoom: false))
                return pick;
        }

        return null;
    }

    /// <summary>
    ///     Of the floor either side of <paramref name="lockerTile"/>, what <see cref="_floodSteps"/> gets to soonest.
    /// </summary>
    private bool TryGetLockerStandTile(Vector2i lockerTile, out Vector2i standTile, out int steps)
    {
        standTile = default;
        steps = int.MaxValue;

        foreach (var offset in ChargeSiteOffsets)
        {
            var tile = lockerTile + offset;

            if (_floodSteps.TryGetValue(tile, out var tileSteps) && tileSteps < steps)
            {
                standTile = tile;
                steps = tileSteps;
            }
        }

        return steps != int.MaxValue;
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

            var tileCoordinates = _npcGridSystem.GetTileCenter(grid, tile);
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
}
