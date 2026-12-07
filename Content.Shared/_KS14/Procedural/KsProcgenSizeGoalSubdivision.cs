using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public enum KsProcgenSizeGoalStrategy : byte { Strips, ConnectedTree, ConnectedTreeRoundRobin, ConnectedTreeWorkSlices, RoomBlocks }

internal sealed record KsProcgenSizeGoalLayout(bool AcrossX, IReadOnlyList<KsProcgenZone> Zones)
{
    public int WidthVariant { get; init; }
    public int CutOrderVariant { get; init; }
    public int BlockRows { get; init; }
    public int BoundaryVariant { get; init; }
    public bool WeightedBlockSizes { get; init; }
    public long CompactnessPenalty { get; init; }
    public bool Reflected { get; init; }
    public KsProcgenSizeGoalStrategy Strategy { get; init; }
}

/// <summary>
/// Orders compact rectangle blocks and strip heuristics before bounded connected-mask alternatives. The initial proposal API
/// preserves unmetered legacy strip callers; CreateSearch explicitly defers connected work until
/// its caller needs another strategy. Final seams and room floor bands remain authoritative.
/// </summary>
internal static partial class KsProcgenSizeGoalSubdivision
{
    internal static IReadOnlyList<KsProcgenSizeGoalLayout> Propose(string networkId, IReadOnlyList<Vector2i> cells,
        IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells, KsProcgenPartitionWorkBudget? workBudget = null)
    {
        var search = CreateSearch(networkId, cells, goals, minimumRoomCells, workBudget: workBudget);
        if (!search.TryGetFirst(workBudget, out var first)) return [];
        // Keep the legacy eager proposal API while primary partition/quota callers consume the
        // resumable search. Accepted strip portfolios still do not invoke the connected strategy.
        if (first!.Strategy is (KsProcgenSizeGoalStrategy.ConnectedTree or KsProcgenSizeGoalStrategy.ConnectedTreeRoundRobin or KsProcgenSizeGoalStrategy.ConnectedTreeWorkSlices) && workBudget != null)
        {
            var layouts = search.Candidates(workBudget).ToReadOnlyList();
            return workBudget.ExhaustedCode == null ? layouts : [];
        }
        return KsProcgenReadOnly.Copy(search);
    }

    internal static KsProcgenSizeGoalSearch CreateSearch(string networkId, IReadOnlyList<Vector2i> cells,
        IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells, KsProcgenPartitionWorkBudget? workBudget = null)
    {
        var strips = ProposeInitialLayouts(networkId, cells, goals, minimumRoomCells, workBudget);
        return workBudget == null ? new(strips) : new(strips, networkId, cells, goals, minimumRoomCells);
    }

    private static IReadOnlyList<KsProcgenSizeGoalLayout> ProposeInitialLayouts(string networkId, IReadOnlyList<Vector2i> cells,
        IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells, KsProcgenPartitionWorkBudget? workBudget)
    {
        if (workBudget != null && !workBudget.CheckActive()) return [];
        var count = goals.Sum(goal => (long) goal.TargetCount);
        if (cells.Count == 0 || count is < 1 or > 256)
            return [];
        var minimumX = int.MaxValue; var minimumY = int.MaxValue;
        var maximumX = int.MinValue; var maximumY = int.MinValue;
        foreach (var cell in cells)
        {
            if (workBudget != null && !workBudget.Expand()) return [];
            minimumX = Math.Min(minimumX, cell.X); minimumY = Math.Min(minimumY, cell.Y);
            maximumX = Math.Max(maximumX, cell.X); maximumY = Math.Max(maximumY, cell.Y);
        }
        var width = (long) maximumX - minimumX + 1;
        var height = (long) maximumY - minimumY + 1;
        // The caller supplies unique connected graph witness cells. Equal bounding area proves
        // complete rectangular coverage, without probing or allocating a potentially huge box.
        if (width < 2 || height < 2)
            return [];
        var ordered = goals.OrderByDescending(goal => goal.MaxCells)
            .ThenBy(goal => goal.Id, StringComparer.Ordinal)
            .SelectMany(goal => Enumerable.Repeat(goal, goal.TargetCount)).ToArray();
        var blocks = KsProcgenRoomBlockSubdivision.Propose(networkId, cells, ordered, minimumRoomCells,
            new(minimumX, minimumY), new((int) width, (int) height), workBudget);
        if (workBudget != null && !workBudget.CheckActive()) return [];
        var layouts = new List<KsProcgenSizeGoalLayout>(blocks);
        if (width * height != cells.Count)
        {
            layouts.AddRange(KsProcgenIrregularSizeGoalSubdivision.Propose(networkId, cells, goals,
                minimumRoomCells, workBudget: workBudget));
            return workBudget != null && !workBudget.CheckActive() ? [] : layouts.ToReadOnlyList();
        }
        foreach (var reflected in new[] { false, true })
        {
            if (reflected && ordered.Length == 1) break;
            foreach (var horizontal in new[] { true, false })
            {
                if (workBudget != null && !workBudget.CheckActive()) return [];
                if (workBudget != null && !workBudget.SubdivisionProbe()) return KsProcgenReadOnly.Copy(layouts);
                var length = (int) (horizontal ? width : height);
                var crossSection = (int) (horizontal ? height : width);
                var widths = new int[ordered.Length];
                var minimums = new int[ordered.Length];
                var maximums = new int[ordered.Length];
                var minimumTotal = 0;
                var maximumTotal = 0;
                var feasible = true;
                for (var index = 0; index < ordered.Length; index++)
                {
                    if (workBudget != null && !workBudget.SubdivisionProbe()) return KsProcgenReadOnly.Copy(layouts);
                    var firstSpatialRoom = reflected ? index == ordered.Length - 1 : index == 0;
                    var wallLoss = firstSpatialRoom ? 0 : crossSection - 1;
                    var minimum = Math.Max(minimumRoomCells, ordered[index].MinCells);
                    widths[index] = Math.Max(2, (minimum + wallLoss + crossSection - 1) / crossSection);
                    minimums[index] = widths[index];
                    maximums[index] = (ordered[index].MaxCells + wallLoss) / crossSection;
                    if (widths[index] > maximums[index]) feasible = false;
                    minimumTotal += widths[index];
                    maximumTotal += maximums[index];
                }
                if (!feasible || minimumTotal > length || maximumTotal < length)
                    continue;
                var spare = length - minimumTotal;
                for (var index = 0; index < widths.Length; index++)
                {
                    if (workBudget != null && !workBudget.SubdivisionProbe()) return KsProcgenReadOnly.Copy(layouts);
                    var addition = Math.Min(spare, maximums[index] - widths[index]);
                    widths[index] += addition;
                    spare -= addition;
                }
                var variants = WidthVariants(widths, minimums, maximums, workBudget);
                if (workBudget != null && !workBudget.CheckActive()) return [];
                for (var variantIndex = 0; variantIndex < variants.Count; variantIndex++)
                {
                    var cuts = new int[widths.Length + 1];
                    for (var index = 0; index < widths.Length; index++) cuts[index + 1] = cuts[index] + variants[variantIndex][index];
                    if (!TryBuildStripZones(networkId, cells, ordered, horizontal, reflected,
                            horizontal ? minimumX : minimumY, cuts, workBudget, out var proposed)) return [];
                    layouts.Add(new(horizontal, proposed)
                        { WidthVariant = variantIndex, Reflected = reflected });
                }
                // One-room layouts are identical on both axes, including IDs and membership.
                if (ordered.Length == 1) break;
            }
        }
        return KsProcgenReadOnly.Copy(layouts);
    }

    /// <summary>
    /// Deterministic breadth-first neighbors redistribute one column between two rooms. Every
    /// vector respects the same width intervals and total length. At most eight vectors and
    /// 4096 donor/recipient checks per axis bound metadata work independently of seam solving.
    /// </summary>
    private static IReadOnlyList<int[]> WidthVariants(int[] first, int[] minimums, int[] maximums,
        KsProcgenPartitionWorkBudget? workBudget)
    {
        var variants = new List<int[]> { first };
        var probes = 0;
        for (var cursor = 0; cursor < variants.Count; cursor++)
        {
            var current = variants[cursor];
            for (var donor = 0; donor < current.Length; donor++)
            {
                if (workBudget != null && !workBudget.SubdivisionProbe()) return variants;
                if (current[donor] <= minimums[donor]) continue;
                for (var recipient = 0; recipient < current.Length; recipient++)
                {
                    if (workBudget != null && !workBudget.SubdivisionProbe()) return variants;
                    if (donor == recipient) continue;
                    if (probes++ >= 4096) { workBudget?.TruncateSubdivision(); return variants; }
                    if (current[recipient] >= maximums[recipient]) continue;
                    var next = current.ToArray();
                    next[donor]--;
                    next[recipient]++;
                    if (variants.Any(previous => previous.SequenceEqual(next))) continue;
                    variants.Add(next);
                    if (variants.Count >= 8) return variants;
                }
            }
        }
        return variants;
    }
}
