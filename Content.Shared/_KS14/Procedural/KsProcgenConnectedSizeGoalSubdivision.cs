using System.Globalization;
using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// Bounded spanning-tree cuts for connected masks that admit no strip quota. A removed subtree
/// and its remainder stay connected, including masks with holes and branches. Normal seams and
/// final room sizes remain separate checks; a tree cut alone does not certify a doorway.
/// </summary>
internal static class KsProcgenConnectedSizeGoalSubdivision
{
    private static readonly Vector2i[] Cardinal = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    internal static IReadOnlyList<KsProcgenSizeGoalLayout> Propose(string networkId,
        IReadOnlyList<Vector2i> cells, IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells,
        KsProcgenPartitionWorkBudget work)
    {
        var count = goals.Sum(goal => (long) goal.TargetCount);
        if (cells.Count is < 1 or > 4096 || count is < 1 or > 64) return [];
        var orderedGoals = goals.OrderBy(goal => goal.MaxCells).ThenBy(goal => goal.Id, StringComparer.Ordinal)
            .SelectMany(goal => Enumerable.Repeat(goal, goal.TargetCount)).ToArray();
        if (orderedGoals.Sum(goal => (long) Math.Max(minimumRoomCells, goal.MinCells)) > cells.Count) return [];
        var all = cells.ToHashSet();
        if (all.Count != cells.Count) return [];
        var orderedCells = KsProcgenGeometry.SortCells(all);
        var roots = new[]
        {
            cells.OrderBy(cell => cell.X).ThenBy(cell => cell.Y).First(),
            cells.OrderByDescending(cell => cell.X).ThenByDescending(cell => cell.Y).First(),
            cells.OrderBy(cell => cell.Y).ThenByDescending(cell => cell.X).First(),
            cells.OrderByDescending(cell => cell.Y).ThenBy(cell => cell.X).First(),
        }.Distinct().ToArray();
        var layouts = new List<KsProcgenSizeGoalLayout>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots)
        for (var direction = 0; direction < 4; direction++)
        {
            if (layouts.Count >= work.MaximumSubdivisionLayouts)
            { work.TruncateSubdivision(); return layouts.ToReadOnlyList(); }
            if (!work.SubdivisionProbe()) return layouts.ToReadOnlyList();
            var children = new Dictionary<Vector2i, List<Vector2i>>();
            var order = new List<Vector2i>();
            var discovered = new HashSet<Vector2i> { root };
            var pending = new Stack<Vector2i>(); pending.Push(root);
            while (pending.TryPeek(out var cell))
            {
                if (!children.TryGetValue(cell, out var descendants))
                {
                    if (!work.Expand()) return [];
                    order.Add(cell);
                    children.Add(cell, descendants = new());
                }
                var advanced = false;
                for (var step = 0; step < 4; step++)
                {
                    var neighbor = cell + Cardinal[(direction + step) % 4];
                    if (!all.Contains(neighbor) || !discovered.Add(neighbor)) continue;
                    descendants.Add(neighbor); pending.Push(neighbor);
                    advanced = true;
                    break;
                }
                if (!advanced) pending.Pop();
            }
            if (order.Count != all.Count) return [];
            var remaining = new HashSet<Vector2i>(all);
            var assigned = new Dictionary<Vector2i, int>();
            var groups = new List<IReadOnlyList<Vector2i>>();
            var probeStopped = false;

            bool CouldFit(IReadOnlyList<Vector2i> proposed, KsProcgenRoomSizeGoal goal)
            {
                var boundary = new HashSet<Vector2i>();
                var neighbors = new HashSet<int>();
                foreach (var cell in proposed)
                {
                    if (!work.Expand()) return false;
                    foreach (var offset in Cardinal)
                        if (assigned.TryGetValue(cell + offset, out var owner))
                        { boundary.Add(cell); neighbors.Add(owner); }
                }
                // Later room IDs own walls against earlier rooms. One doorway per neighboring
                // room can restore at most one threshold; actual overlap/approaches are solved later.
                var largestFloor = Math.Min(proposed.Count, proposed.Count - boundary.Count + neighbors.Count);
                return proposed.Count - boundary.Count <= goal.MaxCells &&
                    largestFloor >= Math.Max(minimumRoomCells, goal.MinCells);
            }

            bool Visit(int index)
            {
                if (layouts.Count >= work.MaximumSubdivisionLayouts)
                { work.TruncateSubdivision(); return false; }
                if (work.ExhaustedCode != null || probeStopped) return false;
                if (index == orderedGoals.Length - 1)
                {
                    var last = KsProcgenGeometry.SortCells(remaining);
                    if (!CouldFit(last, orderedGoals[index])) return false;
                    var labels = new int[orderedCells.Count];
                    for (var position = 0; position < orderedCells.Count; position++)
                    {
                        if (!work.Expand()) return false;
                        labels[position] = assigned.GetValueOrDefault(orderedCells[position], index);
                    }
                    if (!seen.Add(string.Join(",", labels.Select(label => label.ToString(CultureInfo.InvariantCulture))))) return false;
                    var zones = groups.Select((group, ordinal) => new KsProcgenZone(
                        $"{networkId}/SizeGoal/{ordinal:D3}", KsProcgenZoneKind.RoomProposal,
                        group, SizeGoalId: orderedGoals[ordinal].Id)).ToList();
                    zones.Add(new($"{networkId}/SizeGoal/{index:D3}", KsProcgenZoneKind.RoomProposal,
                        last, SizeGoalId: orderedGoals[index].Id));
                    layouts.Add(new(direction % 2 == 0, zones.ToReadOnlyList())
                    { Strategy = KsProcgenSizeGoalStrategy.ConnectedTree, WidthVariant = layouts.Count });
                    return true;
                }
                var sizes = new Dictionary<Vector2i, int>();
                for (var position = order.Count - 1; position >= 0; position--)
                {
                    var cell = order[position];
                    if (!remaining.Contains(cell)) continue;
                    if (!work.Expand()) return false;
                    sizes[cell] = 1 + children[cell].Sum(child => sizes.GetValueOrDefault(child));
                }
                var minimum = Math.Max(minimumRoomCells, orderedGoals[index].MinCells);
                var needed = orderedGoals.Skip(index + 1).Sum(goal => Math.Max(minimumRoomCells, goal.MinCells));
                var midpoint = ((long) minimum + orderedGoals[index].MaxCells) / 2;
                foreach (var candidate in order.Where(cell => cell != root && sizes.TryGetValue(cell, out var size) &&
                             size >= minimum && remaining.Count - size >= needed &&
                             size <= (long) orderedGoals[index].MaxCells + Math.Min(remaining.Count, 4L * assigned.Count))
                             .OrderBy(cell => Math.Abs((long) sizes[cell] - midpoint)).ThenBy(cell => cell.Y).ThenBy(cell => cell.X))
                {
                    if (!work.SubdivisionProbe()) { probeStopped = true; return false; }
                    var subtree = new List<Vector2i>(); var frontier = new Stack<Vector2i>(); frontier.Push(candidate);
                    while (frontier.TryPop(out var cell))
                    {
                        if (!remaining.Contains(cell)) continue;
                        if (!work.Expand()) return false;
                        subtree.Add(cell);
                        foreach (var child in children[cell]) frontier.Push(child);
                    }
                    if (!CouldFit(subtree, orderedGoals[index]))
                    { if (work.ExhaustedCode != null) return false; continue; }
                    foreach (var cell in subtree) { remaining.Remove(cell); assigned.Add(cell, index); }
                    groups.Add(KsProcgenGeometry.SortCells(subtree));
                    Visit(index + 1);
                    groups.RemoveAt(groups.Count - 1);
                    foreach (var cell in subtree) { remaining.Add(cell); assigned.Remove(cell); }
                    if (work.ExhaustedCode != null || probeStopped) return false;
                    if (layouts.Count >= work.MaximumSubdivisionLayouts)
                    { work.TruncateSubdivision(); return false; }
                }
                return false;
            }
            Visit(0);
            if (work.ExhaustedCode != null) return [];
            if (orderedGoals.Length == 1) return layouts.ToReadOnlyList();
            if (probeStopped) return layouts.ToReadOnlyList();
        }
        return layouts.ToReadOnlyList();
    }
}
