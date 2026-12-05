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
}
