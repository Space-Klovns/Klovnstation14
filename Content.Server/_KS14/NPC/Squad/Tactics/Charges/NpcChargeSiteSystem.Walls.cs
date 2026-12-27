using System.Numerics;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Shared._KS14.NPC;
using Content.Shared.Tag;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Squad.Tactics.Charges;

/// <summary>
///     Which wall, or what stands in the way of a shot, a charge goes on to make a way in.
/// </summary>
public sealed partial class NpcChargeSiteSystem
{
    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    /// <summary>
    ///     How many walls to look for a way round to, nearest first.
    /// </summary>
    private const int MaxWallCandidates = 6;

    /// <summary>
    ///     How many tiles either side of what stands between them and a hostile they can see to look for a wall to blow.
    /// </summary>
    private const int BarrierWallReach = 2;

    private readonly Dictionary<Vector2i, int> _farFloodSteps = new();

    private readonly List<(int Steps, Vector2i Room, Vector2i Wall, Vector2i Outside)> _wallCandidates = new();

    /// <summary>
    ///     Within one <see cref="FindWallCharge"/>: for a candidate of <see cref="_wallCandidates"/> that is not a wall, what
    ///         would go, by its tile.
    /// </summary>
    private readonly Dictionary<Vector2i, EntityUid> _barrierTargets = new();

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
            if (memberUid == plan.WatcherUid || !_npcSquadKitSystem.CarriesCharge(memberUid))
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
        var avoidTiles = NpcHuntEntranceSystem.GetAvoidTiles(hunt);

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
                _npcGridSystem.GetTileCenter(grid.Owner, outsideTile),
                outsideTile,
                _npcGridSystem.GetTileCenter(grid.Owner, roomTile),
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
                if (offset == 0 && !_doorQuery.HasComp(hit.HitEntity) && _npcSquadKitSystem.TryGetBreakThreshold(hit.HitEntity, out _))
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

            if (!_npcSquadKitSystem.TryGetBreakThreshold(anchoredUid.Value, out _))
                return null;

            wallUid ??= anchoredUid.Value;
        }

        return wallUid;
    }
}
