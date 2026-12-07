using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

internal static partial class KsProcgenRoomBlockSubdivision
{
    private static readonly Vector2i[] Cardinal = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    private static bool CheckRooms(IReadOnlyList<List<Vector2i>> rooms, Profile profile,
        IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimum, KsProcgenPartitionWorkBudget? work, out bool valid)
    {
        valid = false;
        for (var index = 0; index < rooms.Count; index++)
        {
            var goal = goals.First(goal => goal.Id == profile.Blocks[index].GoalId);
            if (rooms[index].Count < Math.Max(minimum, goal.MinCells)) return true;
            if (!Connected(rooms[index].ToHashSet(), work, out var connected)) return false;
            if (!connected) return true;
        }
        valid = true;
        return true;
    }

    /// <summary>Exchange small edge rectangles between disjoint neighboring pairs; never add/remove target cells.</summary>
    private static bool VaryBoundaries(List<Vector2i>[] source, Profile profile, IReadOnlyList<KsProcgenRoomSizeGoal> goals,
        int minimum, int variant, KsProcgenPartitionWorkBudget? work, out List<Vector2i>[]? result, out bool changed)
    {
        result = null; changed = false;
        if (variant == 0) { result = source; return true; }
        var rooms = new HashSet<Vector2i>[source.Length];
        var ownerByCell = new Dictionary<Vector2i, int>();
        for (var index = 0; index < source.Length; index++)
        {
            rooms[index] = new();
            foreach (var cell in source[index])
            {
                if (work != null && !work.Expand()) return false;
                rooms[index].Add(cell); ownerByCell.Add(cell, index);
            }
        }
        var used = new HashSet<int>();
        for (var first = 0; first < rooms.Length; first++)
        for (var second = first + 1; second < rooms.Length; second++)
        {
            if (!Choice(work)) return false;
            if (used.Contains(first) || used.Contains(second)) continue;
            var bite = new[] { false, true }.Select(reverse => Bite(profile.Blocks[first], profile.Blocks[second], variant, reverse))
                .FirstOrDefault(candidate => candidate.Count > 0 && candidate.All(rooms[first].Contains) &&
                    candidate.Any(cell => Cardinal.Any(offset => rooms[second].Contains(cell + offset))) &&
                    !candidate.Any(cell => Cardinal.Any(offset => ownerByCell.TryGetValue(cell + offset, out var owner) &&
                        owner != first && owner != second)));
            // Do not grow a tiny bay into a third region at a four-way junction: later wall
            // ownership can consume that bay's entire approach. Try the other end instead.
            if (bite == null) continue;
            var donorGoal = goals.First(goal => goal.Id == profile.Blocks[first].GoalId);
            if (rooms[first].Count - bite.Count < Math.Max(minimum, donorGoal.MinCells)) continue;
            foreach (var cell in bite) { rooms[first].Remove(cell); rooms[second].Add(cell); ownerByCell[cell] = second; }
            if (!Connected(rooms[first], work, out var firstConnected) ||
                !Connected(rooms[second], work, out var secondConnected)) return false;
            if (!firstConnected || !secondConnected)
            {
                foreach (var cell in bite) { rooms[second].Remove(cell); rooms[first].Add(cell); ownerByCell[cell] = first; }
                continue;
            }
            used.Add(first); used.Add(second); changed = true;
        }
        result = rooms.Select(room => room.ToList()).ToArray();
        return true;
    }

    private static IReadOnlyList<Vector2i> Bite(Block donor, Block receiver, int variant, bool reverse)
    {
        var minimum = donor.Minimum;
        var maximum = donor.Minimum + donor.Size;
        var otherMaximum = receiver.Minimum + receiver.Size;
        var vertical = maximum.X == receiver.Minimum.X || minimum.X == otherMaximum.X;
        var horizontal = maximum.Y == receiver.Minimum.Y || minimum.Y == otherMaximum.Y;
        if (!vertical && !horizontal) return [];
        var start = vertical ? Math.Max(minimum.Y, receiver.Minimum.Y) : Math.Max(minimum.X, receiver.Minimum.X);
        var end = vertical ? Math.Min(maximum.Y, otherMaximum.Y) : Math.Min(maximum.X, otherMaximum.X);
        if (end - start < 3) return [];
        var normalLength = vertical ? donor.Size.X : donor.Size.Y;
        var tangentialLength = vertical ? donor.Size.Y : donor.Size.X;
        var depth = Math.Min(variant == 1 ? 2 : 1, normalLength - 2);
        var length = Math.Min(2, Math.Min(end - start - 1, tangentialLength - 2));
        if (depth < 1 || length < 1) return [];
        var along = variant == 2 ? start + (end - start - length) / 2 : reverse ? end - length : start;
        var cells = new List<Vector2i>();
        for (var normal = 0; normal < depth; normal++)
        for (var tangent = 0; tangent < length; tangent++)
            cells.Add(vertical ? new(maximum.X == receiver.Minimum.X ? maximum.X - depth + normal : minimum.X + normal, along + tangent) :
                new(along + tangent, maximum.Y == receiver.Minimum.Y ? maximum.Y - depth + normal : minimum.Y + normal));
        return cells;
    }

    private static bool Connected(IReadOnlySet<Vector2i> cells, KsProcgenPartitionWorkBudget? work, out bool connected)
    {
        connected = false;
        if (cells.Count == 0) return true;
        var visited = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        var first = cells.OrderBy(cell => cell.Y).ThenBy(cell => cell.X).First();
        visited.Add(first); queue.Enqueue(first);
        while (queue.TryDequeue(out var cell))
        {
            if (work != null && !work.Expand()) return false;
            foreach (var offset in Cardinal)
            {
                var next = cell + offset;
                if (cells.Contains(next) && visited.Add(next)) queue.Enqueue(next);
            }
        }
        connected = visited.Count == cells.Count;
        return true;
    }
}
