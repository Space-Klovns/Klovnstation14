using Content.Shared._KS14.Extraction.Themes.Hazards;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidBreachSystem
{
    /// <summary>
    ///     Torn floor round a hole: each tile of <paramref name="edge"/>, in order, is re-tiled with one of
    ///         <see cref="KsRaidZoneBreaches.EdgeTiles"/> at <see cref="KsRaidZoneBreaches.EdgeChance"/>. Draws nothing
    ///         where there is nothing to draw, so a theme without edge tiles keeps its stream.
    /// </summary>
    private void RetileEdge(Entity<MapGridComponent> grid, KsRaidZoneBreaches settings, List<Vector2i> edge, System.Random random)
    {
        var totalWeight = 0f;
        foreach (var weighted in settings.EdgeTiles)
        {
            totalWeight += Math.Max(weighted.Weight, 0f);
        }

        if (settings.EdgeChance <= 0f || totalWeight <= 0f)
            return;

        var changes = new List<(Vector2i GridIndices, Tile Tile)>();
        foreach (var tile in edge)
        {
            if (random.NextDouble() >= settings.EdgeChance)
                continue;

            var pick = random.NextDouble() * totalWeight;
            var chosen = settings.EdgeTiles[^1];
            foreach (var weighted in settings.EdgeTiles)
            {
                pick -= Math.Max(weighted.Weight, 0f);
                if (pick < 0f)
                {
                    chosen = weighted;
                    break;
                }
            }

            changes.Add((tile, new Tile(_tileDefinitionManager[chosen.Tile].TileId)));
        }

        if (changes.Count > 0)
            _mapSystem.SetTiles(grid, changes);
    }

    /// <summary>
    ///     Takes the wall fittings round the hole that it left with nothing to hang on or stand on: those of
    ///         <paramref name="edge"/> mounted on a tile the band took (a bitten wall, or floor), and those whose tile
    ///         was re-tiled as no floor (lattice). Every tile against the band is in the edge.
    /// </summary>
    private void RemoveStrandedFittings(Entity<MapGridComponent> grid, HashSet<Vector2i> band, List<Vector2i> edge)
    {
        var stranded = new List<EntityUid>();
        foreach (var tile in edge)
        {
            var floor = _raidTileSystem.IsFloor(grid, tile);
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (_raidTileSystem.TryGetMountTile(anchoredUid.Value, tile, out var mountTile) && (!floor || band.Contains(mountTile)))
                    stranded.Add(anchoredUid.Value);
            }
        }

        foreach (var uid in stranded)
        {
            Del(uid);
        }
    }
}
