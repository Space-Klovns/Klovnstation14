using System.Numerics;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics.Charges;

/// <summary>
///     Whether floor is cut off from the squad, and where just outside a room to go to.
/// </summary>
public sealed partial class NpcChargeSiteSystem
{
    /// <summary>
    ///     How many separate patches of floor outside a room, nearest first, <see cref="TryFindOutsideFromRoom"/> floods out from
    ///         before it gives up.
    /// </summary>
    private const int MaxOutsideChecks = 16;

    /// <summary>
    ///     How far across, in steps from the hostile, a room with no way in can be.
    /// </summary>
    private const int SealedRoomSteps = 24;

    private readonly List<(float DistanceSquared, Vector2i Tile)> _outsideCandidates = new();

    private readonly HashSet<Vector2i> _deadEndTiles = new();

    /// <summary>
    ///     Whether <paramref name="coordinates"/> is cut off from the squad: walking out from there, through every door, nothing
    ///         gets to a member before the floor runs out. A floor that does not run out is somewhere too big to say, and is
    ///         taken to lead somewhere. What it finds becomes the room.
    /// </summary>
    public bool TryPrepareSealedRoom(NpcSquadGroup group, NpcHunt hunt, EntityUid walkerUid, EntityCoordinates coordinates)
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
    public bool IsSealedIn(NpcSquadGroup group, EntityUid walkerUid, EntityCoordinates coordinates, bool besideCounts = false)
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
    ///     The nearest floor to the outside of the room that <paramref name="walkerUid"/> can walk to, and how far that is.
    /// </summary>
    public bool TryFindNearestOutside(NpcHunt hunt, EntityUid walkerUid, NpcSquadTacticsSettings settings, out EntityCoordinates coordinates, out int length)
    {
        coordinates = default;
        length = 0;

        if (!_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid) ||
            Transform(walkerUid).GridUid != grid.Owner)
            return false;

        var walkerTile = _mapSystem.TileIndicesFor(grid, Transform(walkerUid).Coordinates);

        FindWallCandidates(hunt, walkerUid, grid, walkerTile, settings.MaxStageDistance);

        var avoidTiles = NpcHuntEntranceSystem.GetAvoidTiles(hunt);

        var waypoints = new List<Vector2i>();
        var tried = 0;

        foreach (var (_, _, _, outsideTile) in _wallCandidates)
        {
            if (++tried > MaxWallCandidates)
                break;

            waypoints.Clear();
            if (!_npcSquadCoverSystem.TryFindRouteAround(walkerUid, grid, walkerTile, outsideTile, avoidTiles, settings.MaxStageDistance, waypoints, out length))
                continue;

            coordinates = _npcGridSystem.GetTileCenter(grid.Owner, outsideTile);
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
    public bool TryFindOutsideFromRoom(NpcSquadGroup group, NpcHunt hunt, EntityUid walkerUid, out EntityCoordinates coordinates)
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

            coordinates = _npcGridSystem.GetTileCenter(grid.Owner, outsideTile);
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

    public bool IsAnyMemberOn(NpcSquadGroup group, Entity<MapGridComponent> grid, Vector2i tile)
    {
        foreach (var memberUid in group.Members)
        {
            var transformComponent = Transform(memberUid);

            if (transformComponent.GridUid == grid.Owner && _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates) == tile)
                return true;
        }

        return false;
    }
}
