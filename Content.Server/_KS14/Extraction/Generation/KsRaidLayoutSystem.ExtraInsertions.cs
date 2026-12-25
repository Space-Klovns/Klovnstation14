using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Generation;

public sealed partial class KsRaidLayoutSystem
{
    /// <summary>
    ///     The extra deploy points (<see cref="KsRaidThemePrototype.ExtraInsertionCount"/>):
    ///         from the insertions' own candidates by the insertions' own rules, none with a shorter walk to the core
    ///         than the nearest insertion, spread out from the insertions and each other. Fewer where too few tiles
    ///         qualify; none without <paramref name="random"/>, the points' own stream, which nothing else draws from.
    /// </summary>
    private static List<Vector2i> PickExtraInsertions(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<Vector2i> preferred,
        List<Vector2i> avoided,
        Predicate<Vector2i>? farEnough,
        List<Vector2i> insertions,
        List<KsRaidConnector> connectors,
        List<KsRaidRoom> rooms,
        int count,
        System.Random? random)
    {
        if (count <= 0 || random == null)
            return new List<Vector2i>();

        var qualifies = GetExtraInsertionRule(tiles, insertions, connectors, rooms, farEnough);
        preferred = preferred.FindAll(qualifies);
        avoided = avoided.FindAll(qualifies);
        count = Math.Min(count, preferred.Count + avoided.Count);

        // Never null: the count was capped at the candidates.
        var picked = PickInsertions(tiles, preferred, avoided, farEnough: null, count, random, alreadyPicked: insertions)!;
        return picked.GetRange(insertions.Count, picked.Count - insertions.Count);
    }

    /// <summary>
    ///     Which candidate tiles an extra point may take: not an insertion, far enough by the insertions' own rule, and
    ///         walking no less far to the core's connectors than the nearest insertion does. Without a core, whose
    ///         zones go by distance from the insertions, only the rooms of the first zone, as deep as the insertions.
    /// </summary>
    private static Predicate<Vector2i> GetExtraInsertionRule(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        List<Vector2i> insertions,
        List<KsRaidConnector> connectors,
        List<KsRaidRoom> rooms,
        Predicate<Vector2i>? farEnough)
    {
        var insertionSet = new HashSet<Vector2i>(insertions);
        if (connectors.Count == 0)
        {
            var firstZone = new HashSet<Vector2i>();
            foreach (var room in rooms)
            {
                if (room.Zone == 0)
                    firstZone.UnionWith(room.Tiles);
            }

            return tile => !insertionSet.Contains(tile) && firstZone.Contains(tile) && (farEnough?.Invoke(tile) ?? true);
        }

        var coreWalk = KsRaidTileGraph.WalkingDistance(tiles, connectors.ConvertAll(connector => connector.InnerDoor));
        var nearest = int.MaxValue;
        foreach (var insertion in insertions)
        {
            if (coreWalk.TryGetValue(insertion, out var walk))
                nearest = Math.Min(nearest, walk);
        }

        return tile => !insertionSet.Contains(tile)
                       && (farEnough?.Invoke(tile) ?? true)
                       && coreWalk.TryGetValue(tile, out var walk)
                       && walk >= nearest;
    }
}
