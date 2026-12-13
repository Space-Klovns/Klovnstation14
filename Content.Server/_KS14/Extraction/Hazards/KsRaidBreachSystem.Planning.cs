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

        plan.Edge = GetEdge(raidMap, plan.Band);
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

        if (candidate.Kind == KsRaidBreachKind.Cut && !IsDetour(raidMap, settings, candidate, plan, removed))
            return false;

        plan.NewDistance = Walk(raidMap, raidMap.InsertionTiles, removed);
        plan.Band.Sort(KsTileOrder.Compare);
        plan.Island.Sort(KsTileOrder.Compare);
        plan.Edge.Sort(KsTileOrder.Compare);
        return true;
    }

    /// <summary>
    ///     Every tile of the layout against the band, the island's included.
    /// </summary>
    private static List<Vector2i> GetEdge(KsRaidMapComponent raidMap, List<Vector2i> band)
    {
        var bandTiles = new HashSet<Vector2i>(band);
        var edge = new HashSet<Vector2i>();
        foreach (var tile in band)
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (!bandTiles.Contains(next) && raidMap.Distance.ContainsKey(next))
                    edge.Add(next);
            }
        }

        return edge.ToList();
    }

    /// <summary>
    ///     Whether walking round from one half of a cut to the other is a trip of at least
    ///         <see cref="KsRaidZoneBreaches.MinDetour"/> steps, or the shortcut is no shortcut.
    /// </summary>
    private static bool IsDetour(
        KsRaidMapComponent raidMap,
        KsRaidZoneBreaches settings,
        BandCandidate candidate,
        BreachPlan plan,
        HashSet<Vector2i> removed)
    {
        var lowEdge = plan.Edge.FindAll(tile => SideOf(candidate, tile) < 0);
        var highEdge = plan.Edge.FindAll(tile => SideOf(candidate, tile) > 0);
        if (lowEdge.Count == 0 || highEdge.Count == 0)
            return false;

        var round = Walk(raidMap, lowEdge, removed);
        var shortest = int.MaxValue;
        foreach (var tile in highEdge)
        {
            if (round.TryGetValue(tile, out var steps))
                shortest = Math.Min(shortest, steps);
        }

        return shortest >= settings.MinDetour;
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
        return KsRaidReach.WalkingDistance(
            sources.Where(source => !removed.Contains(source)),
            tile => raidMap.Distance.ContainsKey(tile) && !removed.Contains(tile),
            raidMap.Distance.Count);
    }

    private static bool ReachesEverything(KsRaidMapComponent raidMap, Dictionary<Vector2i, int> reach, HashSet<Vector2i> removed)
    {
        return !KsRaidReach.CutsOff(raidMap.Distance.Keys, removed, reach);
    }

    private static bool ReachesAll(Dictionary<Vector2i, int> reach, List<Vector2i> tiles)
    {
        return tiles.TrueForAll(reach.ContainsKey);
    }
}
