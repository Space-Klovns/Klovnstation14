using Content.Server._KS14.Extraction.Generation;
using Content.Server.Decals;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;
using Content.Shared.Decals;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Dressing;

/// <summary>
///     Scatters burn marks and dirt over the floor of the zones that ask for them (<see cref="KsRaidZone.Grime"/>):
///         every floor tile of the zone, rooms and corridors alike, in the tile order, from the stage's own stream. Only
///         decals, so it may run after the grid's tiles are locked; floor open to space (a lattice) gets none.
/// </summary>
public sealed partial class KsRaidGrimeSystem : EntitySystem
{
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private DecalSystem _decalSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;

    public void Scatter(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.Grime != null))
            return;

        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMap.Comp, grid);
        var flags = _raidTileSystem.ClassifyTiles(grid);
        var floor = new List<(Vector2i Tile, KsRaidZoneGrime Grime)>();
        foreach (var (tile, zone) in zoneOfTile)
        {
            if (zone < 0 || zone >= theme.Zones.Count || theme.Zones[zone].Grime is not { } grime)
                continue;

            if ((KsRaidTileSystem.GetFlags(flags, tile) & KsRaidTileFlags.Blocked) != 0)
                continue;

            if (!_mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef) || _turfSystem.IsSpace(tileRef))
                continue;

            floor.Add((tile, grime));
        }

        floor.Sort(static (first, second) => KsTileOrder.Compare(first.Tile, second.Tile));

        var placed = 0;
        foreach (var (tile, grime) in floor)
        {
            var coordinates = new EntityCoordinates(grid.Owner, tile);
            placed += TryScatter(coordinates, grime.Decals, grime.Density, grime.RandomRotation, random) ? 1 : 0;
            placed += TryScatter(coordinates, grime.DirtDecals, grime.DirtDensity, grime.RandomRotation, random) ? 1 : 0;
        }

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {placed} grime decals over {floor.Count} tiles");
    }

    /// <summary>
    ///     One of <paramref name="decals"/> on the tile at <paramref name="density"/>. Draws nothing for an empty list
    ///         or no density.
    /// </summary>
    private bool TryScatter(
        EntityCoordinates coordinates,
        List<ProtoId<DecalPrototype>> decals,
        float density,
        bool randomRotation,
        System.Random random)
    {
        if (decals.Count == 0 || density <= 0f || random.NextDouble() >= density)
            return false;

        var decal = decals[random.Next(decals.Count)];
        var rotation = randomRotation ? Angle.FromDegrees(90 * random.Next(4)) : Angle.Zero;
        return _decalSystem.TryAddDecal(decal, coordinates, out _, rotation: rotation, cleanable: true);
    }
}
