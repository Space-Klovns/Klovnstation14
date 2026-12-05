using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidBreachSystem
{
    private sealed class BreachPlan
    {
        public KsRaidBreachKind Kind;
        public List<Vector2i> Band = new();
        public List<Vector2i> Island = new();
        public List<Vector2i> Edge = new();
        public Dictionary<Vector2i, int> NewDistance = new();
    }

    /// <summary>
    ///     Flood fills the layout without the tiles the candidate would take: every tile of it that could be walked to
    ///         must still be, from the first insertion, with the band's edge (and that of every breach before it) kept
    ///         off as the NPCs keep off them; an island must be cut off by the band alone, whatever the room's doors
    ///         said; and a cut must still be a detour of at least <see cref="KsRaidZoneBreaches.MinDetour"/> steps
    ///         between its sides.
    /// </summary>
    private static bool TryPlan(
        KsRaidMapComponent raidMap,
        KsRaidZoneBreaches settings,
        HashSet<Vector2i> voidTiles,
        BandCandidate candidate,
        out BreachPlan plan)
    {
        plan = new BreachPlan
        {
            Kind = candidate.Kind,
            Band = new List<Vector2i>(candidate.Band),
            Island = new List<Vector2i>(candidate.Island),
        };

        // The edge: every tile of the layout against the band, the island's included.
        var bandTiles = new HashSet<Vector2i>(plan.Band);
        var edge = new HashSet<Vector2i>();
        foreach (var tile in plan.Band)
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (!bandTiles.Contains(next) && raidMap.Distance.ContainsKey(next))
                    edge.Add(next);
            }
        }

        plan.Edge = edge.ToList();
        if (plan.Edge.Count == 0)
            return false;

        var removed = new HashSet<Vector2i>(plan.Band);
        removed.UnionWith(plan.Island);

        // The layout as a whole: nothing that was walkable is cut off, nobody's way to anywhere is lost.
        var first = raidMap.InsertionTiles.Count > 0 ? raidMap.InsertionTiles[0] : default;
        if (raidMap.InsertionTiles.Count == 0 || removed.Contains(first))
            return false;

        var reach = Walk(raidMap, new[] { first }, removed);
        if (!ReachesEverything(raidMap, reach, removed) || !ReachesAll(reach, raidMap.InsertionTiles) || !ReachesAll(reach, raidMap.ExtractionTiles))
            return false;

        // An island is one only if the band alone cuts it off: a band across part of a room can leave its side joined to
        // the rest round the end of an inner wall.
        if (candidate.Kind == KsRaidBreachKind.Island)
        {
            var reachPastBand = Walk(raidMap, new[] { first }, new HashSet<Vector2i>(plan.Band));
            if (plan.Island.Exists(reachPastBand.ContainsKey))
                return false;
        }

        // As the NPCs see it: the edge rows are not for walking on either.
        var keepOff = new HashSet<Vector2i>(removed);
        keepOff.UnionWith(plan.Edge);
        keepOff.UnionWith(voidTiles);
        if (keepOff.Contains(first))
            return false;

        var npcReach = Walk(raidMap, new[] { first }, keepOff);
        if (!ReachesEverything(raidMap, npcReach, keepOff))
            return false;

        if (candidate.Kind == KsRaidBreachKind.Cut)
        {
            var width = Math.Max(1, settings.Width);
            var lowEdge = plan.Edge.FindAll(tile => RowOf(candidate.RowsAlongX, tile) < candidate.Start);
            var highEdge = plan.Edge.FindAll(tile => RowOf(candidate.RowsAlongX, tile) >= candidate.Start + width);
            if (lowEdge.Count == 0 || highEdge.Count == 0)
                return false;

            // Walking round from one half to the other is a trip, or the shortcut is no shortcut.
            var round = Walk(raidMap, lowEdge, removed);
            var shortest = int.MaxValue;
            foreach (var tile in highEdge)
            {
                if (round.TryGetValue(tile, out var steps))
                    shortest = Math.Min(shortest, steps);
            }

            if (shortest < settings.MinDetour)
                return false;
        }

        plan.NewDistance = Walk(raidMap, raidMap.InsertionTiles, removed);
        plan.Band.Sort(KsTileOrder.Compare);
        plan.Island.Sort(KsTileOrder.Compare);
        plan.Edge.Sort(KsTileOrder.Compare);
        return true;
    }

    /// <summary>
    ///     Steps by foot from the nearest of <paramref name="sources"/> over the tiles of the layout, four ways, never
    ///         onto <paramref name="removed"/>.
    /// </summary>
    private static Dictionary<Vector2i, int> Walk(
        KsRaidMapComponent raidMap,
        IEnumerable<Vector2i> sources,
        HashSet<Vector2i> removed)
    {
        var walk = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();
        foreach (var source in sources)
        {
            if (!removed.Contains(source) && walk.TryAdd(source, 0))
                queue.Enqueue(source);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (raidMap.Distance.ContainsKey(next) && !removed.Contains(next) && walk.TryAdd(next, walk[tile] + 1))
                    queue.Enqueue(next);
            }
        }

        return walk;
    }

    private static bool ReachesEverything(KsRaidMapComponent raidMap, Dictionary<Vector2i, int> reach, HashSet<Vector2i> removed)
    {
        foreach (var tile in raidMap.Distance.Keys)
        {
            if (!removed.Contains(tile) && !reach.ContainsKey(tile))
                return false;
        }

        return true;
    }

    private static bool ReachesAll(Dictionary<Vector2i, int> reach, List<Vector2i> tiles)
    {
        return tiles.TrueForAll(reach.ContainsKey);
    }
}
