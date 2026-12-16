using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     Which district's low-voltage network each tile's cable belongs to.
/// </summary>
public sealed partial class KsRaidPowerGridSystem
{
    /// <summary>
    ///     Fills <see cref="KsRaidPowerGridComponent.LowVoltageDistrictOfTile"/>: each tile's district, except that every
    ///         stretch of a district's tiles with no strip on it (the strip's own stretch is the district's) is given to the
    ///         district beside it that shares the most edge with it and has a strip, till none is left that touches one. A
    ///         district's tiles are not one piece (a bulkhead gate of another district can cross the belt), and a
    ///         network can only be joined to the strip across tiles of its own district.
    /// </summary>
    public void AssignLowVoltageDistricts(KsRaidPowerGridComponent gridComponent, Dictionary<Vector2i, KsRaidTileFlags> tiles)
    {
        var labels = new Dictionary<Vector2i, int>(tiles.Count);
        foreach (var tile in tiles.Keys)
        {
            labels[tile] = gridComponent.DistrictOfTile.GetValueOrDefault(tile, KsRaidDistricts.Core);
        }

        var stripTiles = new HashSet<Vector2i>();
        foreach (var strip in gridComponent.Strips.Values)
        {
            stripTiles.UnionWith(strip.Tiles);
            if (strip.JoinTile is { } joinTile)
                stripTiles.Add(joinTile);
        }

        gridComponent.LowVoltageDistrictOfTile = labels;
        while (TryGiveAStretchToANeighbour(gridComponent, labels, stripTiles))
        {
        }
    }

    /// <summary>
    ///     One pass: every stretch of a district that has a strip but none on the stretch goes to its best neighbour that
    ///         is on a strip's stretch. True if any stretch moved.
    /// </summary>
    private static bool TryGiveAStretchToANeighbour(
        KsRaidPowerGridComponent gridComponent,
        Dictionary<Vector2i, int> labels,
        HashSet<Vector2i> stripTiles)
    {
        var stretches = GetStretches(labels);
        var servedTiles = new HashSet<Vector2i>();
        var unserved = new List<HashSet<Vector2i>>();
        foreach (var stretch in stretches)
        {
            if (stretch.Overlaps(stripTiles))
                servedTiles.UnionWith(stretch);
            else if (gridComponent.Strips.ContainsKey(labels[stretch.First()]))
                unserved.Add(stretch);
        }

        var moved = false;
        foreach (var stretch in unserved)
        {
            var shared = new SortedDictionary<int, int>();
            foreach (var tile in stretch)
            {
                foreach (var offset in KsRaidTileSystem.Neighbours)
                {
                    var neighbour = tile + offset;
                    if (servedTiles.Contains(neighbour))
                        shared[labels[neighbour]] = shared.GetValueOrDefault(labels[neighbour]) + 1;
                }
            }

            if (shared.Count == 0)
                continue;

            var best = shared.OrderByDescending(pair => pair.Value).First().Key;
            foreach (var tile in stretch)
            {
                labels[tile] = best;
            }

            moved = true;
        }

        return moved;
    }

    /// <summary>
    ///     The pieces the tiles fall into: touching tiles with one label.
    /// </summary>
    private static List<HashSet<Vector2i>> GetStretches(Dictionary<Vector2i, int> labels)
    {
        var seen = new HashSet<Vector2i>();
        var stretches = new List<HashSet<Vector2i>>();
        foreach (var start in labels.Keys.OrderBy(tile => tile, Comparer<Vector2i>.Create(KsTileOrder.Compare)))
        {
            if (!seen.Add(start))
                continue;

            var stretch = new HashSet<Vector2i> { start };
            var pending = new Stack<Vector2i>([start]);
            while (pending.TryPop(out var tile))
            {
                foreach (var offset in KsRaidTileSystem.Neighbours)
                {
                    var neighbour = tile + offset;
                    if (labels.TryGetValue(neighbour, out var label) && label == labels[start] && seen.Add(neighbour))
                    {
                        stretch.Add(neighbour);
                        pending.Push(neighbour);
                    }
                }
            }

            stretches.Add(stretch);
        }

        return stretches;
    }
}
