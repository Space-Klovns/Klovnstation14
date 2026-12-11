using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared.Power;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The facility's low-voltage cable on a raid with a power grid: cut where two districts touch, so each district's
///         network is its own and is fed by its own strip's area power receiver alone.
/// </summary>
public sealed partial class KsRaidPowerSystem
{
    /// <summary>
    ///     Deletes the low-voltage cable wherever two touching cable tiles are in different districts, so no network spans
    ///         two. Of such a pair the one that loses its cable is the non-door tile (a door keeps its cable: it hangs on it),
    ///         else the one in the higher-numbered district (<see cref="KsRaidDistricts"/>), and never a district's join
    ///         tile or the core's strip. <paramref name="cableTiles"/> loses the tiles cleared.
    /// </summary>
    private void SplitLowVoltage(
        Entity<MapGridComponent> grid,
        KsRaidPowerGridComponent gridComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles)
    {
        var doomed = new HashSet<Vector2i>();
        foreach (var tile in cableTiles)
        {
            var district = _powerGridSystem.GetLowVoltageDistrict(gridComponent, tile);
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var other = tile + offset;
                var otherDistrict = _powerGridSystem.GetLowVoltageDistrict(gridComponent, other);
                if (cableTiles.Contains(other) && otherDistrict != district)
                    doomed.Add(LosesCable(gridComponent, tiles, (tile, district), (other, otherDistrict)));
            }
        }

        var cables = new List<EntityUid>();
        foreach (var tile in doomed)
        {
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (_cableQuery.TryComp(anchoredUid, out var cableComponent) && cableComponent.CableType == CableType.Apc)
                    cables.Add(anchoredUid.Value);
            }
        }

        foreach (var cableUid in cables)
        {
            Del(cableUid);
        }

        cableTiles.ExceptWith(doomed);
    }

    private static Vector2i LosesCable(
        KsRaidPowerGridComponent gridComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        (Vector2i Tile, int District) first,
        (Vector2i Tile, int District) second)
    {
        var firstKeeps = IsJoinRoot(gridComponent, first.Tile);
        var secondKeeps = IsJoinRoot(gridComponent, second.Tile);
        if (firstKeeps != secondKeeps)
            return firstKeeps ? second.Tile : first.Tile;

        var firstDoor = (KsRaidTileSystem.GetFlags(tiles, first.Tile) & KsRaidTileFlags.Door) != 0;
        var secondDoor = (KsRaidTileSystem.GetFlags(tiles, second.Tile) & KsRaidTileFlags.Door) != 0;
        if (firstDoor != secondDoor)
            return firstDoor ? second.Tile : first.Tile;

        return first.District > second.District ? first.Tile : second.Tile;
    }

    /// <summary>
    ///     Whether the tile is where a district's network meets its strip's: the core strip's area power receiver tile, or
    ///         another strip's join tile.
    /// </summary>
    private static bool IsJoinRoot(KsRaidPowerGridComponent gridComponent, Vector2i tile)
    {
        foreach (var strip in gridComponent.Strips.Values)
        {
            if (strip.District == KsRaidDistricts.Core ? strip.Tiles[1] == tile : strip.JoinTile == tile)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Joins each district's low-voltage cable to its own strip's area power receiver, the core's first, laying new
    ///         cable only on the district's own tiles and none beside another district's cable.
    /// </summary>
    private void ConnectDistricts(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> cableTiles,
        KsRaidPowerGridComponent gridComponent,
        EntProtoId cable)
    {
        foreach (var strip in gridComponent.Strips.Values.OrderBy(candidate => candidate.District))
        {
            var root = strip.District == KsRaidDistricts.Core ? strip.Tiles[1] : strip.JoinTile;
            if (root is not { } rootTile)
                continue;

            var district = strip.District;
            ConnectPlant(
                grid,
                tiles,
                cableTiles,
                rootTile,
                cable,
                gridComponent.IsolatedLowVoltageTiles,
                within: tile => _powerGridSystem.GetLowVoltageDistrict(gridComponent, tile) == district);
        }
    }

    /// <summary>
    ///     The tiles of <paramref name="scope"/> with no cable beside them that <paramref name="within"/> refuses.
    /// </summary>
    private static Dictionary<Vector2i, KsRaidTileFlags> GetUnneighbouredTiles(
        Dictionary<Vector2i, KsRaidTileFlags> scope,
        HashSet<Vector2i> cableTiles,
        Func<Vector2i, bool> within)
    {
        var allowed = new Dictionary<Vector2i, KsRaidTileFlags>(scope.Count);
        foreach (var (tile, flags) in scope)
        {
            if (!HasForeignCableBeside(tile, cableTiles, within))
                allowed[tile] = flags;
        }

        return allowed;
    }

    private static bool HasForeignCableBeside(Vector2i tile, HashSet<Vector2i> cableTiles, Func<Vector2i, bool> within)
    {
        foreach (var offset in KsRaidTileSystem.Neighbours)
        {
            var other = tile + offset;
            if (cableTiles.Contains(other) && !within(other))
                return true;
        }

        return false;
    }
}
