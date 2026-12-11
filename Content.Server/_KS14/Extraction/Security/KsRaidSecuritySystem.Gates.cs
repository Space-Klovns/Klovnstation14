using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Security;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Extraction.Security;

/// <summary>
///     The tesla gates beyond the throats (<see cref="KsRaidPassageSecurity"/>): checkpoints across belt gate rooms,
///         gates just inside room doors, and rows across straight hallways. Each kind draws nothing unless the data
///         switches it on, and each comes after the throats, so a theme without them is made as before.
/// </summary>
public sealed partial class KsRaidSecuritySystem
{
    [Dependency] private KsRaidHazardSystem _raidHazardSystem = default!;
    [Dependency] private KsRaidHazardLightSystem _hazardLightSystem = default!;

    private static readonly Vector2i[] PositiveAxes = [new(1, 0), new(0, 1)];

    /// <summary>
    ///     A place for one fixture of gates: its tiles, the zone and the hazard group it counts for, and whether it is
    ///         tried before the others of its group.
    /// </summary>
    private readonly record struct GateSite(List<Vector2i> Tiles, int Zone, int Group, bool Preferred);

    /// <summary>
    ///     For each belt gate room of a zone with a <see cref="KsRaidPassageSecurity.CheckpointChance"/>, in gate order,
    ///         one roll: a row of gates across the room from wall to wall, two or more tiles in from its outer door and
    ///         short of its inner one; where no row is free, one gate just inside the outer door.
    /// </summary>
    private void PlaceCheckpoints(SecurityRun run, KsRaidThemePrototype theme, System.Random random)
    {
        var raidMapComponent = run.RaidMap.Comp;
        foreach (var gate in raidMapComponent.Gates)
        {
            var room = raidMapComponent.Rooms[gate.Room];
            if (gate.Wall != KsGateWall.Belt
                || theme.Zones[room.Zone].PassageSecurity is not { CheckpointChance: > 0f } settings)
            {
                continue;
            }

            var checkpointRoll = random.NextDouble();
            var roomTiles = new HashSet<Vector2i>(room.Tiles);
            if (checkpointRoll >= settings.CheckpointChance || !TryGetInward(gate.DoorA, roomTiles, out var inward))
                continue;

            List<Vector2i> gateTiles = TryFindShieldRow(raidMapComponent, roomTiles, gate.DoorA, inward, firstDepth: 2, minLength: 1, settings.RowWidth + 1, run.Tiles, run.Reserved, out var row)
                ? row
                : [gate.DoorA + inward];

            if (!IsSiteClear(run, gateTiles, settings) || !run.WayOut.KeepsAWayOut(gateTiles))
                continue;

            PlaceGates(run, settings.Gate, gateTiles, KsRaidSecurityKind.Checkpoint, room.Zone);
            PlaceGateLight(run, settings, gateTiles);
        }
    }

    /// <summary>
    ///     <see cref="KsRaidPassageSecurity.Doorways"/>: a gate on the room tile just inside a door whose far side is
    ///         corridor, never in a gate room, a connector room, the generator room or the plant's room.
    /// </summary>
    private void PlaceDoorwayGates(SecurityRun run, KsRaidThemePrototype theme, System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.PassageSecurity is { Doorways.Max: > 0 }))
            return;

        var raidMapComponent = run.RaidMap.Comp;
        var groups = _raidHazardSystem.GetGroups(raidMapComponent);
        var groupOfRoom = new Dictionary<int, int>();
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            foreach (var roomIndex in groups[groupIndex].Rooms)
            {
                groupOfRoom[roomIndex] = groupIndex;
            }
        }

        var roomOfTile = new Dictionary<Vector2i, int>();
        for (var roomIndex = 0; roomIndex < raidMapComponent.Rooms.Count; roomIndex++)
        {
            foreach (var tile in raidMapComponent.Rooms[roomIndex].Tiles)
            {
                roomOfTile[tile] = roomIndex;
            }
        }

        var candidates = new List<GateSite>();
        foreach (var (door, flags) in run.Tiles)
        {
            if ((flags & KsRaidTileFlags.Door) == 0
                || !TryGetDoorway(run, roomOfTile, door, out var inward, out var roomIndex)
                || !groupOfRoom.TryGetValue(roomIndex, out var groupIndex))
            {
                continue;
            }

            var room = raidMapComponent.Rooms[roomIndex];
            if (room.Role is KsRaidRoomRole.Gate or KsRaidRoomRole.Connector
                || room.IsGenerator
                || room.Tiles.Exists(tile => run.PlantTiles.Contains(tile)))
            {
                continue;
            }

            candidates.Add(new GateSite([door + inward], room.Zone, groupIndex, Preferred: false));
        }

        PlaceCountedSites(run, theme, groups, candidates, settings => settings.Doorways, KsRaidSecurityKind.DoorwayGate, random);
    }

    /// <summary>
    ///     Whether <paramref name="door"/> opens from exactly one room tile (<paramref name="inward"/> the step to it,
    ///         of room <paramref name="roomIndex"/>) straight onto a reachable corridor tile.
    /// </summary>
    private static bool TryGetDoorway(
        SecurityRun run,
        Dictionary<Vector2i, int> roomOfTile,
        Vector2i door,
        out Vector2i inward,
        out int roomIndex)
    {
        inward = default;
        roomIndex = -1;
        foreach (var offset in KsRaidTileSystem.Neighbours)
        {
            if (!roomOfTile.TryGetValue(door + offset, out var neighbourRoom))
                continue;

            // Between two rooms, or two tiles of one: not a doorway.
            if (roomIndex >= 0)
                return false;

            inward = offset;
            roomIndex = neighbourRoom;
        }

        var outside = door - inward;
        return roomIndex >= 0
               && !roomOfTile.ContainsKey(outside)
               && run.RaidMap.Comp.Distance.ContainsKey(outside)
               && KsRaidTileSystem.GetFlags(run.Tiles, outside) == KsRaidTileFlags.Free;
    }

    /// <summary>
    ///     <see cref="KsRaidPassageSecurity.Rows"/>: a gate on each tile of a cross-section of a straight hallway exactly
    ///         <see cref="KsRaidPassageSecurity.RowWidth"/> wide (<see cref="KsRaidTileSystem.IsStraightSection"/>).
    ///         Rows beside a line of airlocks across the hallway are tried first.
    /// </summary>
    private void PlaceRowGates(SecurityRun run, KsRaidThemePrototype theme, System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.PassageSecurity is { Rows.Max: > 0 }))
            return;

        var raidMapComponent = run.RaidMap.Comp;
        var groups = _raidHazardSystem.GetGroups(raidMapComponent);
        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMapComponent, run.Grid);
        var roomTiles = new HashSet<Vector2i>();
        foreach (var room in raidMapComponent.Rooms)
        {
            roomTiles.UnionWith(room.Tiles);
        }

        var candidates = new List<GateSite>();
        foreach (var start in raidMapComponent.Distance.Keys)
        {
            if (!zoneOfTile.TryGetValue(start, out var zone)
                || theme.Zones[zone].PassageSecurity is not { Rows.Max: > 0 } settings)
            {
                continue;
            }

            foreach (var across in PositiveAxes)
            {
                if (!KsRaidTileSystem.IsStraightSection(raidMapComponent, run.Tiles, roomTiles, run.Reserved, start, across, settings.RowWidth, settings.RowMargin))
                    continue;

                var groupIndex = KsRaidHazardSystem.GetGroupIndexOfTile(raidMapComponent, groups, start, zone);
                if (groupIndex < 0)
                    continue;

                var rowTiles = Enumerable.Range(0, settings.RowWidth).Select(step => start + across * step).ToList();
                var besideAirlocks = IsBesideAirlockLine(run.Tiles, start, across, settings.RowWidth, settings.RowMargin);
                candidates.Add(new GateSite(rowTiles, zone, groupIndex, besideAirlocks));
            }
        }

        PlaceCountedSites(run, theme, groups, candidates, settings => settings.Rows, KsRaidSecurityKind.RowGate, random);
    }

    /// <summary>
    ///     Whether the cross-section just past the row's straight margin, on either side along the hallway, is a line of
    ///         doors as wide as the row, walled at both ends: the row guards a corridor doorway.
    /// </summary>
    private static bool IsBesideAirlockLine(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i start,
        Vector2i across,
        int width,
        int margin)
    {
        var along = new Vector2i(across.Y, across.X);
        foreach (var side in new[] { 1, -1 })
        {
            var first = start + along * (side * (margin + 1));
            if ((KsRaidTileSystem.GetFlags(tiles, first - across) & KsRaidTileFlags.Blocked) == 0
                || (KsRaidTileSystem.GetFlags(tiles, first + across * width) & KsRaidTileFlags.Blocked) == 0)
            {
                continue;
            }

            var allDoors = true;
            for (var step = 0; step < width; step++)
            {
                allDoors &= (KsRaidTileSystem.GetFlags(tiles, first + across * step) & KsRaidTileFlags.Door) != 0;
            }

            if (allDoors)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Per group, in group order, of a zone whose count of this kind (<paramref name="countOf"/>) has a
    ///         <see cref="KsRaidGateCount.Max"/>: draws how many, shuffles the group's sites (nearest the insertions
    ///         first, then by tile, before the shuffle), tries the preferred ones first, and places sites while under
    ///         the count and clear of everything (<see cref="IsSiteClear"/>, <see cref="KsRaidWayOutGuard"/>).
    /// </summary>
    /// <summary>
    ///     The hazard light of a gate site (a checkpoint, a row, a throat or a doorway), by its first gate tile, which is
    ///         at the wall end of a row, or on each side it is approached from; the tiles it takes are kept clear of the
    ///         fixtures placed after.
    /// </summary>
    private void PlaceGateLight(SecurityRun run, KsRaidPassageSecurity settings, List<Vector2i> gateTiles)
    {
        if (settings.HazardLight is not { } hazardLight)
            return;

        run.Reserved.UnionWith(_hazardLightSystem.TryPlaceAtSite(
            run.RaidMap,
            run.Grid,
            run.Tiles,
            hazardLight,
            gateTiles,
            settings.HazardLightBothSides));
    }

    private void PlaceCountedSites(
        SecurityRun run,
        KsRaidThemePrototype theme,
        List<(int Zone, List<int> Rooms)> groups,
        List<GateSite> candidates,
        Func<KsRaidPassageSecurity, KsRaidGateCount> countOf,
        KsRaidSecurityKind kind,
        System.Random random)
    {
        var distance = run.RaidMap.Comp.Distance;

        // The dictionaries' order is not the seed's: nearest first, ties by tile, then by axis.
        candidates.Sort((first, second) =>
        {
            var byDistance = distance[first.Tiles[0]].CompareTo(distance[second.Tiles[0]]);
            if (byDistance != 0)
                return byDistance;

            var byTile = KsTileOrder.Compare(first.Tiles[0], second.Tiles[0]);
            return byTile != 0 ? byTile : KsTileOrder.Compare(first.Tiles[^1], second.Tiles[^1]);
        });

        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            var zone = groups[groupIndex].Zone;
            if (theme.Zones[zone].PassageSecurity is not { } settings || countOf(settings) is not { Max: > 0 } count)
                continue;

            // Drawn for every group the kind is on in, so the stream does not depend on what the others came to.
            var countRoll = random.Next(count.Min, Math.Max(count.Min, count.Max) + 1);
            var groupSites = candidates.FindAll(site => site.Group == groupIndex && site.Zone == zone);
            KsRaidRandom.Shuffle(groupSites, random);

            var placed = 0;
            foreach (var site in groupSites.Where(site => site.Preferred).Concat(groupSites.Where(site => !site.Preferred)))
            {
                if (placed >= countRoll)
                    break;

                if (!IsSiteClear(run, site.Tiles, settings) || !run.WayOut.KeepsAWayOut(site.Tiles))
                    continue;

                PlaceGates(run, settings.Gate, site.Tiles, kind, zone);
                PlaceGateLight(run, settings, site.Tiles);

                placed++;
            }
        }
    }

    /// <summary>
    ///     Every tile free and not reserved, off the corridor lights, at least
    ///         <see cref="KsRaidPassageSecurity.SafeDistance"/> steps from the insertions, and
    ///         <see cref="KsRaidPassageSecurity.MinSpacing"/> from every other site.
    /// </summary>
    private static bool IsSiteClear(SecurityRun run, List<Vector2i> gateTiles, KsRaidPassageSecurity settings)
    {
        foreach (var tile in gateTiles)
        {
            if (!IsFree(run.Tiles, run.Reserved, tile)
                || run.LightTiles.Contains(tile)
                || !run.RaidMap.Comp.Distance.TryGetValue(tile, out var distance)
                || distance < settings.SafeDistance)
            {
                return false;
            }
        }

        return IsSpaced(run, gateTiles, settings.MinSpacing);
    }

    /// <summary>
    ///     Whether every one of <paramref name="gateTiles"/> is <paramref name="minSpacing"/> or more from every site,
    ///         by the larger of the two axes.
    /// </summary>
    private static bool IsSpaced(SecurityRun run, List<Vector2i> gateTiles, int minSpacing)
    {
        foreach (var tile in gateTiles)
        {
            if (run.Sites.Exists(site => Math.Max(Math.Abs(site.X - tile.X), Math.Abs(site.Y - tile.Y)) < minSpacing))
                return false;
        }

        return true;
    }
}
