using System.Diagnostics.CodeAnalysis;
using Robust.Shared.Map.Components;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The high-voltage trunk from the generator to each strip, and the signs at a strip's room.
/// </summary>
public sealed partial class KsRaidPowerGridSystem
{
    /// <summary>
    ///     Lays the trunk: a tree of high-voltage cable from the generator (and the core's substation beside it) to the
    ///         lead tile of each other strip, nearest to the generator first, each run the cheapest from any tile of the
    ///         trunk so far (<see cref="KsRaidCableRouter"/>). Strip tiles are never run over but the end of the run; the
    ///         trunk's cable under a strip's substation and the lead is laid with the strip. False, with the reason, if a
    ///         strip cannot be reached.
    /// </summary>
    private bool TryLayTrunk(
        Entity<MapGridComponent> grid,
        KsRaidPowerGridSettings settings,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i[] coreSpot,
        List<KsRaidStrip> strips,
        KsRaidPowerGridComponent gridComponent,
        [NotNullWhen(false)] out string? failure)
    {
        failure = null;
        var trunk = gridComponent.TrunkTiles;
        trunk.Add(coreSpot[0]);
        trunk.Add(coreSpot[1]);
        SpawnAt(grid, settings.TrunkCable, coreSpot[0]);

        var routable = GetTrunkRoutableTiles(tiles, strips);
        var wallDistances = KsRaidCableRouter.GetWallDistances(tiles);
        var others = strips.Skip(1).OrderBy(strip => KsTileMath.Manhattan(strip.SubstationTile, coreSpot[0])).ThenBy(strip => strip.District).ToList();
        foreach (var strip in others)
        {
            var target = strip.LeadTile ?? strip.SubstationTile;
            if (!KsRaidCableRouter.TryFindRun(routable, [target], trunk, [], out var path, wallDistances: wallDistances))
            {
                failure = $"the trunk cannot reach the {KsRaidDistricts.GetName(strip.District)} district's substation";
                return false;
            }

            foreach (var step in path)
            {
                if (trunk.Add(step))
                    SpawnAt(grid, settings.TrunkCable, step);
            }

            if (strip.LeadTile is { } leadTile)
            {
                trunk.Add(leadTile);
                SpawnAt(grid, settings.LeadCable ?? settings.TrunkCable, leadTile);
            }

            trunk.Add(strip.SubstationTile);
        }

        return true;
    }

    /// <summary>
    ///     The tiles a trunk run may cross: all but the strips' machines (and their wall mounts), where a run ends beside
    ///         one and never crosses it, and, beside a substation that has a lead, the tiles other than the lead: a cable
    ///         on a tile beside a substation joins it, so cutting the lead must leave the substation without the trunk.
    /// </summary>
    private static Dictionary<Vector2i, KsRaidTileFlags> GetTrunkRoutableTiles(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        List<KsRaidStrip> strips)
    {
        var stripTiles = new HashSet<Vector2i>();
        foreach (var strip in strips)
        {
            stripTiles.UnionWith(strip.Tiles);
        }

        var routable = new Dictionary<Vector2i, KsRaidTileFlags>(tiles.Count);
        foreach (var (tile, flags) in tiles)
        {
            if (!stripTiles.Contains(tile) || strips.Exists(strip => strip.LeadTile == null && strip.SubstationTile == tile))
                routable[tile] = flags;
        }

        foreach (var strip in strips.Where(strip => strip.LeadTile != null))
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                if (strip.SubstationTile + offset != strip.LeadTile)
                    routable.Remove(strip.SubstationTile + offset);
            }
        }

        return routable;
    }

    /// <summary>
    ///     Hangs the settings' sign beside each door of each strip's room outside the core, so a saboteur or a technician
    ///         finds the strip.
    /// </summary>
    private void PlaceRoomSigns(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidPowerGridSettings settings,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        List<KsRaidStrip> strips)
    {
        if (settings.RoomSign is not { } roomSign)
            return;

        var signed = new HashSet<Vector2i>();
        foreach (var strip in strips)
        {
            if (strip.District == KsRaidDistricts.Core)
                continue;

            var room = raidMap.Comp.Rooms[strip.Room];
            foreach (var (door, intoRoom) in KsRaidTileSystem.GetRoomDoors(raidMap.Comp, room, tiles))
            {
                _wallSignSystem.PlaceSign(grid, tiles, signed, roomSign, door, -intoRoom, arrowRotation: null);
            }
        }
    }
}
