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

    private sealed class FitCheck
    {
        public bool Fits;
    }

    internal static IReadOnlyList<KsProcgenSizeGoalLayout> Propose(string networkId,
        IReadOnlyList<Vector2i> cells, IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells,
        KsProcgenPartitionWorkBudget work)
    {
        using var cursor = new Cursor(networkId, cells, goals, minimumRoomCells);
        var layouts = new List<KsProcgenSizeGoalLayout>();
        while (cursor.TryNext(work, out var layout)) layouts.Add(layout!);
        return work.ExhaustedCode == null ? layouts.ToReadOnlyList() : [];
    }

    /// <summary>Retains private cut state between advances, without retaining a caller's work ledger.</summary>
    internal sealed class Cursor(string networkId, IReadOnlyList<Vector2i> cells,
        IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells) : IDisposable
    {
        private KsProcgenPartitionWorkBudget? _work;
        private IEnumerator<KsProcgenSizeGoalLayout>? _iterator;
        private int _maximumLayouts = 64;
        private bool _finished;
        private bool _advancing;
        private KsProcgenPartitionWorkBudget Work => _work ??
            throw new InvalidOperationException("Connected subdivision requires an active advance budget.");

        internal bool TryNext(KsProcgenPartitionWorkBudget work, out KsProcgenSizeGoalLayout? layout)
        {
            layout = null;
            if (_advancing) throw new InvalidOperationException("Connected subdivision cannot advance reentrantly.");
            if (_finished || !work.CheckActive()) { Dispose(); return false; }
            _maximumLayouts = Math.Min(_maximumLayouts, work.MaximumSubdivisionLayouts);
            _work = work; _advancing = true;
            try
            {
                _iterator ??= Enumerate().GetEnumerator();
                if (!_iterator.MoveNext() || !work.CheckActive()) { Dispose(); return false; }
                layout = _iterator.Current;
                return true;
            }
            catch
            {
                Dispose();
                throw;
            }
            finally { _work = null; _advancing = false; }
        }

        public void Dispose()
        {
            _finished = true;
            var iterator = _iterator; _iterator = null;
            iterator?.Dispose();
        }

        private IEnumerable<KsProcgenSizeGoalLayout> Enumerate()
        {
            var count = goals.Sum(goal => (long) goal.TargetCount);
            if (cells.Count is < 1 or > 4096 || count is < 1 or > 64) yield break;
            var orderedGoals = goals.OrderBy(goal => goal.MaxCells).ThenBy(goal => goal.Id, StringComparer.Ordinal)
                .SelectMany(goal => Enumerable.Repeat(goal, goal.TargetCount)).ToArray();
            if (orderedGoals.Sum(goal => (long) Math.Max(minimumRoomCells, goal.MinCells)) > cells.Count) yield break;
            var all = cells.ToHashSet();
            if (all.Count != cells.Count) yield break;
            var orderedCells = KsProcgenGeometry.SortCells(all);
            var roots = new[]
            {
                cells.OrderBy(cell => cell.X).ThenBy(cell => cell.Y).First(),
                cells.OrderByDescending(cell => cell.X).ThenByDescending(cell => cell.Y).First(),
                cells.OrderBy(cell => cell.Y).ThenByDescending(cell => cell.X).First(),
                cells.OrderByDescending(cell => cell.Y).ThenBy(cell => cell.X).First(),
            }.Distinct().ToArray();
            var emitted = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var disconnected = false;
            var trees = new Queue<IEnumerator<KsProcgenSizeGoalLayout?>>();
            foreach (var root in roots)
            for (var direction = 0; direction < 4; direction++)
                trees.Enqueue(Tree(root, direction).GetEnumerator());
            foreach (var candidate in Interleave(trees))
                if (candidate != null) yield return candidate;

            // Both tree roots and their independent cut-order searches share this scheduler.
            // Null checkpoints stay internal; only complete unique layouts leave Enumerate.
            IEnumerable<KsProcgenSizeGoalLayout?> Interleave(Queue<IEnumerator<KsProcgenSizeGoalLayout?>> pendingBranches)
            {
                try
                {
                    while (pendingBranches.TryDequeue(out var branch))
                    {
                        var retained = false;
                        try
                        {
                            if (!Work.CheckActive() || disconnected) yield break;
                            if (emitted >= _maximumLayouts)
                            { Work.TruncateSubdivision(); yield break; }
                            var expandedAtStart = Work.ExpandedCells;
                            var probesAtStart = Work.SubdivisionProbes;
                            var checkpoints = 0;
                            while (branch.MoveNext())
                            {
                                if (!Work.CheckActive() || disconnected) yield break;
                                if (branch.Current is { } candidate)
                                {
                                    pendingBranches.Enqueue(branch); retained = true;
                                    yield return candidate;
                                    // Root/direction/order cannot change one-room ownership.
                                    if (orderedGoals.Length == 1) yield break;
                                    break;
                                }
                                yield return null;
                                checkpoints++;
                                var charged = (long) Work.ExpandedCells - expandedAtStart + Work.SubdivisionProbes - probesAtStart;
                                if (orderedGoals.Length > 1 && Math.Max(charged, checkpoints) >= Work.MaximumSubdivisionSliceWork)
                                {
                                    pendingBranches.Enqueue(branch); retained = true;
                                    break;
                                }
                            }
                        }
                        finally { if (!retained) branch.Dispose(); }
                    }
                }
                finally
                {
                    foreach (var branch in pendingBranches) branch.Dispose();
                }
            }

            // Null is an internal cooperative checkpoint, never an exposed layout candidate.
            IEnumerable<KsProcgenSizeGoalLayout?> Tree(Vector2i root, int direction)
            {
                if (emitted >= _maximumLayouts)
                { Work.TruncateSubdivision(); yield break; }
                if (!Work.SubdivisionProbe()) yield break;
                yield return null;
                var children = new Dictionary<Vector2i, List<Vector2i>>();
                var order = new List<Vector2i>();
                var discovered = new HashSet<Vector2i> { root };
                var pending = new Stack<Vector2i>(); pending.Push(root);
                while (pending.TryPeek(out var cell))
                {
                    if (!children.TryGetValue(cell, out var descendants))
                    {
                        if (!Work.Expand()) yield break;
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
                    yield return null;
                }
                if (order.Count != all.Count) { disconnected = true; yield break; }
                var orders = new Queue<IEnumerator<KsProcgenSizeGoalLayout?>>();
                for (var cutOrder = 0; cutOrder < (orderedGoals.Length == 1 ? 1 : 4); cutOrder++)
                    orders.Enqueue(SearchOrder(cutOrder).GetEnumerator());
                foreach (var layout in Interleave(orders)) yield return layout;

                IEnumerable<KsProcgenSizeGoalLayout?> SearchOrder(int cutOrder)
                {
                    var remaining = new HashSet<Vector2i>();
                    if (!Work.SubdivisionProbe()) yield break;
                    yield return null;
                    foreach (var cell in all)
                    {
                        if (!Work.Expand()) yield break;
                        remaining.Add(cell);
                        yield return null;
                    }
                    var assigned = new Dictionary<Vector2i, int>();
                    var groups = new List<IReadOnlyList<Vector2i>>();
                    var probeStopped = false;

                    IEnumerable<KsProcgenSizeGoalLayout?> ScanFit(IReadOnlyList<Vector2i> proposed,
                        KsProcgenRoomSizeGoal goal, FitCheck result)
                    {
                        var boundary = new HashSet<Vector2i>();
                        var neighbors = new HashSet<int>();
                        foreach (var cell in proposed)
                        {
                            if (!Work.Expand()) yield break;
                            foreach (var offset in Cardinal)
                                if (assigned.TryGetValue(cell + offset, out var owner))
                                { boundary.Add(cell); neighbors.Add(owner); }
                            yield return null;
                        }
                        // Later room IDs own walls against earlier rooms. One doorway per neighboring
                        // room can restore at most one threshold; actual overlap/approaches are solved later.
                        var largestFloor = Math.Min(proposed.Count, proposed.Count - boundary.Count + neighbors.Count);
                        result.Fits = proposed.Count - boundary.Count <= goal.MaxCells &&
                            largestFloor >= Math.Max(minimumRoomCells, goal.MinCells);
                    }

                    IEnumerable<KsProcgenSizeGoalLayout?> PrepareCuts(int index, List<Vector2i> candidates)
                    {
                        var sizes = new Dictionary<Vector2i, int>();
                        for (var position = order.Count - 1; position >= 0; position--)
                        {
                            var cell = order[position];
                            if (!Work.Expand()) yield break;
                            if (remaining.Contains(cell))
                                sizes[cell] = 1 + children[cell].Sum(child => sizes.GetValueOrDefault(child));
                            yield return null;
                        }
                        var minimum = Math.Max(minimumRoomCells, orderedGoals[index].MinCells);
                        var needed = orderedGoals.Skip(index + 1).Sum(goal => Math.Max(minimumRoomCells, goal.MinCells));
                        var midpoint = ((long) minimum + orderedGoals[index].MaxCells) / 2;
                        var eligible = new List<Vector2i>();
                        foreach (var cell in order)
                        {
                            if (!Work.Expand()) yield break;
                            if (cell != root && sizes.TryGetValue(cell, out var size) && size >= minimum &&
                                remaining.Count - size >= needed &&
                                size <= (long) orderedGoals[index].MaxCells + Math.Min(remaining.Count, 4L * assigned.Count))
                                eligible.Add(cell);
                            yield return null;
                        }
                        var balanced = eligible.OrderBy(cell => Math.Abs((long) sizes[cell] - midpoint))
                            .ThenBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray();
                        candidates.AddRange(cutOrder switch
                        {
                            // Move the best cut behind its nearest competitor at every depth, rather
                            // than exhausting only late-room variations below the first root cut.
                            1 => balanced.Skip(1).Concat(balanced.Take(1)).ToArray(),
                            2 => eligible.OrderBy(cell => sizes[cell]).ThenBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray(),
                            3 => eligible.OrderByDescending(cell => sizes[cell]).ThenByDescending(cell => cell.Y).ThenByDescending(cell => cell.X).ToArray(),
                            _ => balanced,
                        });
                    }

                    IEnumerable<KsProcgenSizeGoalLayout?> Visit(int index)
                    {
                        if (emitted >= _maximumLayouts)
                        { Work.TruncateSubdivision(); yield break; }
                        if (Work.ExhaustedCode != null || probeStopped) yield break;
                        if (index == orderedGoals.Length - 1)
                        {
                            var last = KsProcgenGeometry.SortCells(remaining);
                            var fit = new FitCheck();
                            foreach (var checkpoint in ScanFit(last, orderedGoals[index], fit)) yield return checkpoint;
                            if (!fit.Fits) yield break;
                            var labels = new int[orderedCells.Count];
                            for (var position = 0; position < orderedCells.Count; position++)
                            {
                                if (!Work.Expand()) yield break;
                                labels[position] = assigned.GetValueOrDefault(orderedCells[position], index);
                                yield return null;
                            }
                            if (!seen.Add(string.Join(",", labels.Select(label => label.ToString(CultureInfo.InvariantCulture))))) yield break;
                            var zones = groups.Select((group, ordinal) => new KsProcgenZone(
                                $"{networkId}/SizeGoal/{ordinal:D3}", KsProcgenZoneKind.RoomProposal,
                                group, SizeGoalId: orderedGoals[ordinal].Id)).ToList();
                            zones.Add(new($"{networkId}/SizeGoal/{index:D3}", KsProcgenZoneKind.RoomProposal,
                                last, SizeGoalId: orderedGoals[index].Id));
                            var layout = new KsProcgenSizeGoalLayout(direction % 2 == 0, zones.ToReadOnlyList())
                            { Strategy = KsProcgenSizeGoalStrategy.ConnectedTreeWorkSlices, WidthVariant = emitted++, CutOrderVariant = cutOrder };
                            yield return layout;
                            yield break;
                        }
                        var candidates = new List<Vector2i>();
                        foreach (var checkpoint in PrepareCuts(index, candidates)) yield return checkpoint;
                        if (!Work.CheckActive()) yield break;
                        foreach (var candidate in candidates)
                        {
                            if (!Work.SubdivisionProbe()) { probeStopped = true; yield break; }
                            yield return null;
                            var subtree = new List<Vector2i>(); var frontier = new Stack<Vector2i>(); frontier.Push(candidate);
                            while (frontier.TryPop(out var cell))
                            {
                                if (!remaining.Contains(cell)) continue;
                                if (!Work.Expand()) yield break;
                                subtree.Add(cell);
                                foreach (var child in children[cell]) frontier.Push(child);
                                yield return null;
                            }
                            var fit = new FitCheck();
                            foreach (var checkpoint in ScanFit(subtree, orderedGoals[index], fit)) yield return checkpoint;
                            if (!fit.Fits)
                            { if (Work.ExhaustedCode != null) yield break; continue; }
                            var transitioned = 0;
                            var groupAdded = false;
                            try
                            {
                                foreach (var cell in subtree)
                                {
                                    // Reserve the reverse visit before changing private branch state.
                                    // Rollback must finish even if cancellation/disposal stops this iterator.
                                    if (!Work.Expand() || !Work.Expand()) yield break;
                                    remaining.Remove(cell); assigned.Add(cell, index);
                                    transitioned++;
                                    yield return null;
                                }
                                groups.Add(KsProcgenGeometry.SortCells(subtree));
                                groupAdded = true;
                                foreach (var layout in Visit(index + 1)) yield return layout;
                            }
                            finally
                            {
                                if (groupAdded) groups.RemoveAt(groups.Count - 1);
                                for (var position = 0; position < transitioned; position++)
                                {
                                    remaining.Add(subtree[position]); assigned.Remove(subtree[position]);
                                }
                            }
                            if (Work.ExhaustedCode != null || probeStopped) yield break;
                            if (emitted >= _maximumLayouts)
                            { Work.TruncateSubdivision(); yield break; }
                        }
                        yield break;
                    }
                    foreach (var layout in Visit(0)) yield return layout;
                    if (Work.ExhaustedCode != null) yield break;
                    if (orderedGoals.Length == 1) yield break;
                    if (probeStopped) yield break;
                }
            }
        }
    }
}
