using System.Numerics;
using Content.Server._KS14.NPC.Perception;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     The sweep: which tiles of the room have been seen, and who heads for which of the rest.
/// </summary>
public sealed partial class NpcHuntSearchSystem
{
    /// <summary>
    ///     How far apart, in tiles, members sweeping the room try to keep the tiles they head for, so they spread out
    ///         rather than all walking to the same corner.
    /// </summary>
    private const float SweepSpacing = 4f;

    private readonly List<Vector2i> _newlySeenTiles = new();

    /// <summary>
    ///     What one member can see from where it stands, rebuilt for each member in turn. Reused.
    /// </summary>
    private readonly NpcSightField _coverageSightField = new();

    /// <summary>
    ///     What each member can see from where it stands, by its index in <see cref="NpcSquadGroup.Members"/>, for
    ///         <see cref="NpcSquadTacticsSettings.SearchCohesion"/>. Grown as needed and reused.
    /// </summary>
    private readonly List<NpcSightField> _cohesionSightFields = new();

    /// <summary>
    ///     Marks every room tile a member can see from within <see cref="NpcSquadTacticsSettings.ClearRange"/> as seen.
    ///         Worked out in the grid's own frame, then put into the world with the grid's current transform, so it is
    ///         right on a moving grid too.
    /// </summary>
    public void UpdateCoverage(NpcSquadGroup group, NpcHunt hunt)
    {
        if (hunt.UnseenTiles.Count == 0 ||
            !_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return;

        var gridUid = grid.Owner;
        var (_, _, worldMatrix, invWorldMatrix) = _transformSystem.GetWorldPositionRotationMatrixWithInv(gridUid);
        var clearRangeSquared = group.Settings.ClearRange * group.Settings.ClearRange;

        _newlySeenTiles.Clear();

        foreach (var memberUid in group.Members)
        {
            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var memberLocalPosition = Vector2.Transform(memberMapCoordinates.Position, invWorldMatrix);

            // One gathering of what could block the member's sight, then a few tests a tile, rather than a tile walk
            //      a tile: the same answers, for a fraction of the work over a room.
            _npcLineOfSightSystem.BuildSightField(memberMapCoordinates, group.Settings.ClearRange, _coverageSightField);

            foreach (var tile in hunt.UnseenTiles)
            {
                var tileLocalPosition = _mapSystem.TileCenterToVector(grid, tile);
                if ((tileLocalPosition - memberLocalPosition).LengthSquared() > clearRangeSquared)
                    continue;

                var tileMapCoordinates = new MapCoordinates(Vector2.Transform(tileLocalPosition, worldMatrix), memberMapCoordinates.MapId);
                if (_npcLineOfSightSystem.InLineOfSight(_coverageSightField, tileMapCoordinates))
                    _newlySeenTiles.Add(tile);
            }
        }

        foreach (var tile in _newlySeenTiles)
        {
            hunt.UnseenTiles.Remove(tile);
        }
    }

    /// <summary>
    ///     How much of the room's floor has been seen, from 0 to 1. A hunt with no room has nothing to sweep.
    /// </summary>
    public static float GetCoverage(NpcHunt hunt)
    {
        return hunt.RoomTiles.Count == 0 ? 1f : 1f - hunt.UnseenTiles.Count / (float) hunt.RoomTiles.Count;
    }

    /// <summary>
    ///     Drops sweeps that are done - the tile has been seen - and gives up on ones that are taking too long, which
    ///         most likely means the tile cannot be got to.
    /// </summary>
    private void UpdateSweeps(NpcSquadGroup group, NpcHunt hunt)
    {
        _freeMembers.Clear();

        foreach (var (memberUid, sweep) in hunt.Sweeps)
        {
            if (!group.Members.Contains(memberUid) || !hunt.UnseenTiles.Contains(sweep.Tile))
            {
                _freeMembers.Add(memberUid);
                continue;
            }

            if (group.Now - sweep.AssignedAt < group.Settings.SearchPointTimeout)
                continue;

            hunt.UnseenTiles.Remove(sweep.Tile);
            _freeMembers.Add(memberUid);
        }

        foreach (var memberUid in _freeMembers)
        {
            hunt.Sweeps.Remove(memberUid);
        }
    }

    /// <summary>
    ///     Sends every member with nothing else to check towards the nearest unseen tile, keeping clear of the tiles the
    ///         others are sweeping towards where it can. With <see cref="NpcSquadTacticsSettings.SearchCohesion"/>, a
    ///         tile no squadmate can see counts as that much further, so they sweep in sight of each other.
    /// </summary>
    private void AssignSweeps(NpcSquadGroup group, NpcHunt hunt)
    {
        if (hunt.UnseenTiles.Count == 0 ||
            !_npcGridSystem.TryGetGrid(hunt.GridUid, out var grid))
            return;

        var gridUid = grid.Owner;
        var (_, _, worldMatrix, invWorldMatrix) = _transformSystem.GetWorldPositionRotationMatrixWithInv(gridUid);
        var cohesive = group.Settings.SearchCohesion > 0f && group.Members.Count > 1;
        var cohesionFieldsBuilt = false;

        for (var memberIndex = 0; memberIndex < group.Members.Count; memberIndex++)
        {
            var memberUid = group.Members[memberIndex];
            if (hunt.Sweeps.ContainsKey(memberUid) || TryGetAssignedPoint(hunt, memberUid, out _))
                continue;

            // Only once some member needs a sweep, and then once for all of them.
            if (cohesive && !cohesionFieldsBuilt)
            {
                BuildCohesionSightFields(group);
                cohesionFieldsBuilt = true;
            }

            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var memberLocalPosition = Vector2.Transform(memberMapCoordinates.Position, invWorldMatrix);
            Vector2i? best = null;
            Vector2i? bestCrowded = null;
            var bestDistance = float.MaxValue;
            var bestCrowdedDistance = float.MaxValue;

            foreach (var tile in hunt.UnseenTiles)
            {
                var tilePosition = _mapSystem.TileCenterToVector(grid, tile);
                var distance = (tilePosition - memberLocalPosition).Length();

                if (cohesive)
                {
                    var tileMapCoordinates = new MapCoordinates(Vector2.Transform(tilePosition, worldMatrix), memberMapCoordinates.MapId);
                    if (!InSquadmatesSight(group, memberIndex, tileMapCoordinates))
                        distance += group.Settings.SearchCohesion;
                }

                if (IsNearOtherSweep(hunt, grid, tilePosition))
                {
                    if (distance < bestCrowdedDistance)
                    {
                        bestCrowdedDistance = distance;
                        bestCrowded = tile;
                    }

                    continue;
                }

                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                best = tile;
            }

            if ((best ?? bestCrowded) is { } chosen)
                hunt.Sweeps[memberUid] = new NpcHuntSweep(chosen, group.Now);
        }
    }

    /// <summary>
    ///     Fills <see cref="_cohesionSightFields"/>: what each member can see, out to
    ///         <see cref="NpcSquadTacticsSettings.SearchCohesionRange"/>.
    /// </summary>
    private void BuildCohesionSightFields(NpcSquadGroup group)
    {
        while (_cohesionSightFields.Count < group.Members.Count)
        {
            _cohesionSightFields.Add(new NpcSightField());
        }

        for (var i = 0; i < group.Members.Count; i++)
        {
            _npcLineOfSightSystem.BuildSightField(_transformSystem.GetMapCoordinates(group.Members[i]), group.Settings.SearchCohesionRange, _cohesionSightFields[i]);
        }
    }

    /// <summary>
    ///     Whether any member but the one at <paramref name="memberIndex"/> can see <paramref name="coordinates"/>, as
    ///         <see cref="BuildCohesionSightFields"/> last worked out.
    /// </summary>
    private bool InSquadmatesSight(NpcSquadGroup group, int memberIndex, MapCoordinates coordinates)
    {
        for (var i = 0; i < group.Members.Count; i++)
        {
            if (i != memberIndex && _npcLineOfSightSystem.InLineOfSight(_cohesionSightFields[i], coordinates))
                return true;
        }

        return false;
    }

    private bool IsNearOtherSweep(NpcHunt hunt, Entity<MapGridComponent> grid, Vector2 tilePosition)
    {
        foreach (var sweep in hunt.Sweeps.Values)
        {
            if ((_mapSystem.TileCenterToVector(grid, sweep.Tile) - tilePosition).LengthSquared() < SweepSpacing * SweepSpacing)
                return true;
        }

        return false;
    }
}
