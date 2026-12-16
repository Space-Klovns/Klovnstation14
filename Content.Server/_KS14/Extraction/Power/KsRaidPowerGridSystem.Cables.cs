using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared.Power;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Power;

// The one place that finds and removes low-voltage cable by tile.
public sealed partial class KsRaidPowerGridSystem
{
    /// <summary>
    ///     Every low-voltage cable anchored on <paramref name="tiles"/>.
    /// </summary>
    public IEnumerable<EntityUid> EnumerateLowVoltageCables(Entity<MapGridComponent> grid, IEnumerable<Vector2i> tiles)
    {
        foreach (var tile in tiles)
        {
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (_cableQuery.TryComp(anchoredUid, out var cableComponent) && cableComponent.CableType == CableType.Apc)
                    yield return anchoredUid.Value;
            }
        }
    }

    /// <summary>
    ///     Deletes every low-voltage cable anchored on <paramref name="tiles"/>.
    /// </summary>
    public void RemoveLowVoltageCables(Entity<MapGridComponent> grid, IEnumerable<Vector2i> tiles)
    {
        // Gathered whole first: deleting changes what the enumerator walks.
        foreach (var cableUid in EnumerateLowVoltageCables(grid, tiles).ToList())
        {
            Del(cableUid);
        }
    }

    public bool HasLowVoltageCable(Entity<MapGridComponent> grid, Vector2i tile)
    {
        return EnumerateLowVoltageCables(grid, [tile]).Any();
    }

    /// <summary>
    ///     <paramref name="tiles"/> and the tiles beside them: the area a cable must keep clear of, as cables join only
    ///         their four neighbours.
    /// </summary>
    public static HashSet<Vector2i> WithNeighbours(IEnumerable<Vector2i> tiles)
    {
        var area = new HashSet<Vector2i>();
        foreach (var tile in tiles)
        {
            area.Add(tile);
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                area.Add(tile + offset);
            }
        }

        return area;
    }
}
