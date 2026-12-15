using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.Power.Components;
using Content.Shared.Power;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Power;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     Standing the plant: the generator and its injector on a cable of their own (a theme without a grid), or the
///         generator at the head of the district grid's trunk, the core's strip beside it (a theme with one).
/// </summary>
public sealed partial class KsRaidPowerSystem
{
    /// <summary>
    ///     The spots of a plant without a grid: the generator's tile and the injector's beside it, east or north of it.
    /// </summary>
    private static IEnumerable<Vector2i[]> GetPlantSpotsAt(Vector2i tile)
    {
        yield return [tile, tile + new Vector2i(1, 0)];
        yield return [tile, tile + new Vector2i(0, 1)];
    }

    /// <summary>
    ///     Stands the generator and the injector, each on a low-voltage cable, joined only to each other unless the plant
    ///         joins the network. The grid's cable tiles.
    /// </summary>
    private HashSet<Vector2i> PlacePlant(
        KsRaidPowerComponent raidPowerComponent,
        Entity<MapGridComponent> grid,
        KsRaidPowerSettings power,
        Vector2i generatorTile,
        Vector2i injectorTile)
    {
        if (!power.JoinNetwork)
            _powerGridSystem.RemoveLowVoltageCables(grid, KsRaidPowerGridSystem.WithNeighbours([generatorTile, injectorTile]));

        var cableTiles = GetLowVoltageCableTiles(grid);
        LayCable(grid, cableTiles, generatorTile, power.Cable);
        LayCable(grid, cableTiles, injectorTile, power.Cable);
        var generatorUid = SpawnAtPosition(power.Generator, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, generatorTile));
        raidPowerComponent.Generator = generatorUid;
        raidPowerComponent.Injector = SpawnAtPosition(power.Injector, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, injectorTile));

        if (power.JoinNetwork)
            SilenceRivalSources(grid, generatorUid);

        return cableTiles;
    }

    /// <summary>
    ///     Stands the generator, silences the atlas's own power, and has the grid system build the district strips: the
    ///         core's from <paramref name="plantTiles"/> (the generator's tile, then the strip's three). The grid's low
    ///         voltage cable tiles, strips' included. False, with the reason, if the grid cannot be built.
    /// </summary>
    private bool TryPlaceGridPlant(
        Entity<KsRaidMapComponent> raidMap,
        KsRaidPowerComponent raidPowerComponent,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidPowerSettings power,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        Vector2i[] plantTiles,
        System.Random random,
        out HashSet<Vector2i> cableTiles,
        [NotNullWhen(false)] out string? failure)
    {
        cableTiles = [];
        var generatorUid = SpawnAtPosition(power.Generator, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, plantTiles[0]));
        raidPowerComponent.Generator = generatorUid;
        SilenceTemplatePower(grid, generatorUid);

        if (!_powerGridSystem.TryBuild(raidMap, grid, theme, power, tiles, reserved, raidPowerComponent.PlantRoom, plantTiles, random, out failure))
            return false;

        raidPowerComponent.Injector = _powerGridQuery.Comp(raidMap).Strips[KsRaidDistricts.Core].Relay;
        cableTiles = GetLowVoltageCableTiles(grid);
        return true;
    }

    /// <summary>
    ///     Leaves the grid's generator the facility's only source at any voltage: every APC is deleted, every high and
    ///         medium voltage cable (the atlas's engineering rooms) with them, so the trunk joins nothing of the atlas's,
    ///         and every other supplier and battery of the power network is disabled, so the machines left standing are
    ///         dead scenery that can never feed the trunk.
    /// </summary>
    private void SilenceTemplatePower(Entity<MapGridComponent> grid, EntityUid generatorUid)
    {
        var removed = new List<EntityUid>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            if (_apcQuery.HasComp(childUid)
                || _cableQuery.TryComp(childUid, out var cableComponent) && cableComponent.CableType is CableType.HighVoltage or CableType.MediumVoltage)
            {
                removed.Add(childUid);
                continue;
            }

            if (childUid != generatorUid && _supplierQuery.TryComp(childUid, out var supplierComponent))
                supplierComponent.Enabled = false;

            if (_networkBatteryQuery.TryComp(childUid, out var batteryComponent))
                batteryComponent.Enabled = false;
        }

        foreach (var uid in removed)
        {
            Del(uid);
        }
    }
}
