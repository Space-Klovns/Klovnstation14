using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>Bounded two-axis rectangle candidates; actual seams and final floor bands are solved later.</summary>
internal static partial class KsProcgenRoomBlockSubdivision
{
    private const int MaximumProfiles = 8;
    private readonly record struct Block(string GoalId, Vector2i Minimum, Vector2i Size);
    private sealed record Profile(bool AcrossX, bool Reflected, bool Weighted, int Rows,
        int[] RowCuts, int[][] ColumnCuts, int[] RowOffsets, Block[] Blocks, long Penalty);

    internal static IReadOnlyList<KsProcgenSizeGoalLayout> Propose(string networkId, IReadOnlyList<Vector2i> cells,
        IReadOnlyList<KsProcgenRoomSizeGoal> orderedGoals, int minimumRoomCells,
        Vector2i minimum, Vector2i size, KsProcgenPartitionWorkBudget? work)
    {
        if (orderedGoals.Count is < 3 or > 256 || size.X < 4 || size.Y < 4) return [];
        var fullRectangle = (long) size.X * size.Y == cells.Count;
        var profiles = new List<Profile>();
        foreach (var profile in Profiles())
        {
            profiles.Add(profile);
            if (profiles.Count == MaximumProfiles) break;
        }
        if (work != null && !work.CheckActive()) return [];
        var layouts = new List<KsProcgenSizeGoalLayout>();
        foreach (var profile in profiles.OrderBy(profile => profile.Penalty))
        {
            var buckets = profile.Blocks.Select(_ => new List<Vector2i>()).ToArray();
            foreach (var cell in cells)
            {
                if (work != null && !work.Expand()) return [];
                var along = profile.AcrossX ? cell.X - minimum.X : cell.Y - minimum.Y;
                var across = profile.AcrossX ? cell.Y - minimum.Y : cell.X - minimum.X;
                if (profile.Reflected)
                {
                    along = (profile.AcrossX ? size.X : size.Y) - 1 - along;
                    across = (profile.AcrossX ? size.Y : size.X) - 1 - across;
                }
                var row = Interval(profile.RowCuts, across);
                if (row < 0 || row >= profile.ColumnCuts.Length) return [];
                var column = Interval(profile.ColumnCuts[row], along);
                if (column < 0 || column >= profile.ColumnCuts[row].Length - 1) return [];
                var logical = profile.RowOffsets[row] + column;
                var spatial = profile.Reflected ? buckets.Length - 1 - logical : logical;
                buckets[spatial].Add(cell);
            }
            if (work != null && !work.CheckActive()) return [];
            if (!CheckRooms(buckets, profile, orderedGoals, minimumRoomCells, work, out var valid)) return [];
            if (!valid) continue;
            foreach (var boundary in new[] { 0, 1, 2 })
            {
                if (!VaryBoundaries(buckets, profile, orderedGoals, minimumRoomCells, boundary, work,
                        out var selected, out var changed))
                    return work != null && work.ExhaustedCode == null ? Ordered(layouts) : [];
                if (boundary != 0 && !changed) continue;
                var zones = selected!.Select((bucket, index) => new KsProcgenZone(
                    $"{networkId}/SizeGoal/{index:D3}", KsProcgenZoneKind.RoomProposal,
                    KsProcgenGeometry.SortCells(bucket), SizeGoalId: profile.Blocks[index].GoalId)).ToReadOnlyList();
                layouts.Add(new(profile.AcrossX, zones)
                {
                    Strategy = KsProcgenSizeGoalStrategy.RoomBlocks, Reflected = profile.Reflected,
                    WidthVariant = layouts.Count, BlockRows = profile.Rows, BoundaryVariant = boundary,
                    WeightedBlockSizes = profile.Weighted, CompactnessPenalty = profile.Penalty,
                });
                if (layouts.Count == MaximumProfiles) return Ordered(layouts);
            }
        }
        return Ordered(layouts);

        IEnumerable<Profile> Profiles()
        {
            foreach (var acrossX in new[] { true, false })
            {
                var rowLength = acrossX ? size.X : size.Y;
                var stackLength = acrossX ? size.Y : size.X;
                var maximumRows = Math.Min(orderedGoals.Count - 1, stackLength / 2);
                // Approximately square rooms: rows^2 * rowLength approaches roomCount * stackLength.
                var rowCounts = Enumerable.Range(2, Math.Max(0, maximumRows - 1))
                    .OrderBy(rows => Math.Abs((long) rows * rows * rowLength - (long) orderedGoals.Count * stackLength));
                foreach (var rows in rowCounts)
                foreach (var weighted in new[] { false, true })
                {
                    if (!Choice(work)) yield break;
                    var counts = Enumerable.Range(0, rows).Select(row =>
                        orderedGoals.Count / rows + (row < orderedGoals.Count % rows ? 1 : 0)).ToArray();
                    if (counts.Any(count => count * 2 > rowLength)) continue;
                    var weights = new long[orderedGoals.Count];
                    for (var index = 0; index < weights.Length; index++)
                    {
                        if (!Choice(work)) yield break;
                        weights[index] = weighted ? Math.Max(1L,
                            ((long) Math.Max(minimumRoomCells, orderedGoals[index].MinCells) + orderedGoals[index].MaxCells) / 2) : 1L;
                    }
                    var rowWeights = new long[rows];
                    var offsets = new int[rows];
                    var offset = 0;
                    for (var row = 0; row < rows; row++)
                    {
                        offsets[row] = offset;
                        for (var column = 0; column < counts[row]; column++)
                        {
                            if (!Choice(work)) yield break;
                            rowWeights[row] += weights[offset++];
                        }
                    }
                    if (!TryCuts(stackLength, rowWeights, work, out var rowCuts)) yield break;
                    var columnCuts = new int[rows][];
                    for (var row = 0; row < rows; row++)
                    {
                        if (!TryCuts(rowLength, weights.Skip(offsets[row]).Take(counts[row]).ToArray(), work, out var cuts)) yield break;
                        columnCuts[row] = cuts!;
                    }
                    foreach (var reflected in new[] { false, true })
                    {
                        var blocks = new Block[orderedGoals.Count];
                        long penalty = 0;
                        var fits = true;
                        for (var row = 0; row < rows; row++)
                        for (var column = 0; column < counts[row]; column++)
                        {
                            if (!Choice(work)) yield break;
                            var logical = offsets[row] + column;
                            var goal = orderedGoals[logical];
                            var width = columnCuts[row][column + 1] - columnCuts[row][column];
                            var height = rowCuts![row + 1] - rowCuts[row];
                            var area = (long) width * height;
                            // Border ownership can only remove perimeter cells. Never reject a
                            // potentially legal post-seam floor using a fabricated exact wall loss.
                            if (area < Math.Max(minimumRoomCells, goal.MinCells) ||
                                fullRectangle && (long) Math.Max(0, width - 2) * Math.Max(0, height - 2) > goal.MaxCells) fits = false;
                            var along = columnCuts[row][column];
                            var across = rowCuts[row];
                            if (reflected) { along = rowLength - along - width; across = stackLength - across - height; }
                            var blockMinimum = minimum + (acrossX ? new Vector2i(along, across) : new Vector2i(across, along));
                            var blockSize = acrossX ? new Vector2i(width, height) : new Vector2i(height, width);
                            var spatial = reflected ? blocks.Length - 1 - logical : logical;
                            blocks[spatial] = new(goal.Id, blockMinimum, blockSize);
                            penalty += (long) (width + height) * (width + height) * 1024 / area;
                        }
                        if (!fits) continue;
                        var duplicate = false;
                        foreach (var previous in profiles)
                        {
                            var same = true;
                            for (var index = 0; index < blocks.Length; index++)
                            {
                                if (!Choice(work)) yield break;
                                if (previous.Blocks[index] != blocks[index]) { same = false; break; }
                            }
                            if (same) { duplicate = true; break; }
                        }
                        if (!duplicate) yield return new(acrossX, reflected, weighted, rows,
                            rowCuts!, columnCuts, offsets, blocks, penalty);
                    }
                }
            }
        }
    }

    private static IReadOnlyList<KsProcgenSizeGoalLayout> Ordered(IEnumerable<KsProcgenSizeGoalLayout> layouts) =>
        layouts.OrderBy(layout => layout.BoundaryVariant == 0).ThenBy(layout => layout.CompactnessPenalty).ToReadOnlyList();

    private static bool Choice(KsProcgenPartitionWorkBudget? work) => work == null || work.SubdivisionProbe();

    private static int Interval(int[] cuts, int coordinate)
    {
        var boundary = Array.BinarySearch(cuts, coordinate);
        return boundary >= 0 ? boundary : ~boundary - 1;
    }

    /// <summary>Reserve two cells per segment, then distribute spare length proportionally without rounding loss.</summary>
    private static bool TryCuts(int length, long[] weights, KsProcgenPartitionWorkBudget? work, out int[]? cuts)
    {
        cuts = null;
        long total = 0;
        foreach (var weight in weights)
        {
            if (!Choice(work)) return false;
            total += weight;
        }
        var result = new int[weights.Length + 1];
        var spare = length - 2 * weights.Length;
        long prefix = 0;
        for (var index = 0; index < weights.Length; index++)
        {
            if (!Choice(work)) return false;
            prefix += weights[index];
            result[index + 1] = 2 * (index + 1) + (int) (spare * prefix / total);
        }
        cuts = result;
        return true;
    }
}
