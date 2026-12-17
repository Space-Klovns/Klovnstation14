using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    /// <summary>
    ///     Every site a turret may stand on, listed by the group the tile is in: a tile against a wall, clear of the
    ///         fixtures, in a room facing a door (an entrance) or at a corridor corner. In tile order, not the
    ///         dictionary's.
    /// </summary>
    private List<TurretSite>[] GetTurretSitesOfGroups(
        KsRaidMapComponent raidMap,
        KsRaidThemePrototype theme,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Dictionary<Vector2i, int> zoneOfTile,
        List<(int Zone, List<int> Rooms)> groups,
        HashSet<Vector2i> reserved)
    {
        var roomOfTile = new Dictionary<Vector2i, int>();
        for (var roomIndex = 0; roomIndex < raidMap.Rooms.Count; roomIndex++)
        {
            foreach (var tile in raidMap.Rooms[roomIndex].Tiles)
            {
                roomOfTile[tile] = roomIndex;
            }
        }

        var groupOfRoom = new int[raidMap.Rooms.Count];
        Array.Fill(groupOfRoom, -1);
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            foreach (var roomIndex in groups[groupIndex].Rooms)
            {
                groupOfRoom[roomIndex] = groupIndex;
            }
        }

        var starts = new List<Vector2i>(raidMap.Distance.Keys);
        starts.Sort(KsTileOrder.Compare);

        var clearanceOfZone = new Dictionary<int, float>();
        var sitesOfGroup = new List<TurretSite>[groups.Count];
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            sitesOfGroup[groupIndex] = new List<TurretSite>();
            if (theme.Zones[groups[groupIndex].Zone].Turrets is { } settings && !clearanceOfZone.ContainsKey(groups[groupIndex].Zone))
                clearanceOfZone[groups[groupIndex].Zone] = GetTurretClearance(settings);
        }

        foreach (var tile in starts)
        {
            if (!zoneOfTile.TryGetValue(tile, out var tileZone) || theme.Zones[tileZone].Turrets == null)
                continue;

            var inRoom = roomOfTile.TryGetValue(tile, out var roomIndex);
            var groupIndex = inRoom
                ? groupOfRoom[roomIndex]
                : KsRaidTileSystem.GetGroupIndexOfTile(raidMap, groups, tile, tileZone);
            if (groupIndex < 0 || groups[groupIndex].Zone != tileZone)
                continue;

            if (!IsTurretTile(tiles, reserved, tile) || !IsClearOfFixtures(raidMap, tile, clearanceOfZone[tileZone]))
                continue;

            if (inRoom ? SeesDoor(tiles, tile) : IsCorner(tiles, tile))
                sitesOfGroup[groupIndex].Add(new TurretSite(tile, inRoom ? TurretSiteKind.Entrance : TurretSiteKind.Corner, groupIndex));
        }

        return sitesOfGroup;
    }

    /// <summary>
    ///     Places up to <paramref name="count"/> turrets from the sites of one group, each picked by weight, and
    ///         returns how many it placed. A site too close to a placed turret, or that would pinch a passage, is
    ///         dropped.
    /// </summary>
    private int PlaceTurretsInGroup(
        Entity<MapGridComponent> grid,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        List<TurretSite> sites,
        KsRaidZoneTurrets settings,
        int count,
        HashSet<Vector2i> reserved,
        HashSet<Vector2i> turretTiles,
        List<Vector2i> placedTiles,
        System.Random random)
    {
        var placed = 0;
        while (placed < count && sites.Count > 0)
        {
            var totalWeight = 0f;
            foreach (var site in sites)
            {
                totalWeight += GetTurretSiteWeight(settings, site);
            }

            var roll = (float) random.NextDouble() * totalWeight;
            var picked = sites.Count - 1;
            for (var siteIndex = 0; siteIndex < sites.Count; siteIndex++)
            {
                roll -= GetTurretSiteWeight(settings, sites[siteIndex]);
                if (roll < 0f)
                {
                    picked = siteIndex;
                    break;
                }
            }

            var chosen = sites[picked];
            sites.RemoveAt(picked);

            if (placedTiles.Exists(other => KsTileMath.Chebyshev(other, chosen.Tile) < settings.MinSpacing)
                || !KeepsPassageWhole(tiles, turretTiles, chosen.Tile))
            {
                continue;
            }

            var facing = Angle.FromDegrees(90 * random.Next(4));
            hazardComponent.Turrets.Add(KsRaidHazardPlacement.SpawnAnchored(
                EntityManager, _mapSystem, _transformSystem, grid, settings.Turret, chosen.Tile, facing));
            hazardComponent.ReservedTiles.Add(chosen.Tile);
            reserved.Add(chosen.Tile);
            turretTiles.Add(chosen.Tile);
            placedTiles.Add(chosen.Tile);
            placed++;
        }

        return placed;
    }
}
