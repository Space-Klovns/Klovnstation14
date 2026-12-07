using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public static partial class KsProcgenPartitionPlanner
{
    private sealed record SeamChoice(KsProcgenPartitionDoor Door, IReadOnlyList<Vector2i> Band);
    private sealed record SeamChoices(string First, string Second, IReadOnlyList<SeamChoice> Choices);

    /// <summary>
    /// Enumerate whole seam configurations with private reversible prefix state. A later seam may
    /// not wall over any earlier door's threshold or approaches. Failed final connectivity audits
    /// backtrack openings before the caller considers merging logical rooms.
    /// </summary>
    private static bool TryJointSeams(IReadOnlyList<SeamChoices> seams, IReadOnlySet<Vector2i> fixedWalls,
        IReadOnlyList<KsProcgenPartitionDoor> fixedDoors, KsProcgenPartitionWorkBudget work,
        Func<HashSet<Vector2i>, List<KsProcgenPartitionDoor>, bool> accept,
        out HashSet<Vector2i> walls, out List<KsProcgenPartitionDoor> doors)
    {
        walls = new(); doors = new();
        // A later empty domain makes every prefix impossible. Detect it before enumerating prefixes.
        foreach (var seam in seams)
            if (!work.Probe() || seam.Choices.Count == 0) return false;
        var wallClaims = new Dictionary<Vector2i, int>();
        var clearClaims = new Dictionary<Vector2i, int>();
        var thresholds = new HashSet<Vector2i>();
        static void Change(Dictionary<Vector2i, int> claims, Vector2i cell, int delta)
        {
            claims.TryGetValue(cell, out var count);
            if (count + delta == 0) claims.Remove(cell);
            else claims[cell] = count + delta;
        }
        foreach (var cell in fixedWalls)
        {
            if (!work.Probe()) return false;
            wallClaims.Add(cell, 1);
        }
        foreach (var door in fixedDoors)
        {
            if (!work.Probe() || !thresholds.Add(door.Threshold)) return false;
            foreach (var cell in new[] { door.Threshold, door.InsideApproach, door.OutsideApproach })
            {
                if (!work.Probe() || wallClaims.ContainsKey(cell)) return false;
                Change(clearClaims, cell, 1);
            }
        }
        var selected = new SeamChoice?[seams.Count];
        var nextChoice = new int[seams.Count];
        var depth = 0;
        while (true)
        {
            if (!work.Probe()) return false;
            if (depth == seams.Count)
            {
                var candidateWalls = new HashSet<Vector2i>();
                foreach (var cell in wallClaims.Keys)
                {
                    if (!work.Probe()) return false;
                    candidateWalls.Add(cell);
                }
                var candidateDoors = new List<KsProcgenPartitionDoor>();
                foreach (var door in fixedDoors.Concat(selected.Select(choice => choice!.Door)))
                {
                    if (!work.Probe()) return false;
                    candidateDoors.Add(door);
                }
                if (accept(candidateWalls, candidateDoors))
                {
                    walls = candidateWalls; doors = candidateDoors;
                    return true;
                }
                if (!work.CheckActive() || depth == 0) return false;
                depth--;
                Undo(depth);
                continue;
            }
            var seam = seams[depth];
            if (nextChoice[depth] == seam.Choices.Count)
            {
                nextChoice[depth] = 0;
                if (depth == 0) return false;
                depth--;
                Undo(depth);
                continue;
            }
            var candidate = seam.Choices[nextChoice[depth]++];
            var choice = candidate.Door;
            if (!work.Probe()) return false;
            if (thresholds.Contains(choice.Threshold)) continue;
            var clearance = new[] { choice.Threshold, choice.InsideApproach, choice.OutsideApproach };
            var compatible = true;
            foreach (var cell in clearance)
            {
                if (!work.Probe()) return false;
                if (wallClaims.ContainsKey(cell)) compatible = false;
            }
            foreach (var cell in candidate.Band)
            {
                if (!work.Probe()) return false;
                if (cell != choice.Threshold && (clearClaims.ContainsKey(cell) || clearance.Contains(cell))) compatible = false;
            }
            if (!compatible) continue;
            // Reserve both mutation directions before changing prefix state. Unwinding never needs
            // a new allowance or cancellation-sensitive callback to restore a private prefix.
            foreach (var cell in candidate.Band)
                if (cell != choice.Threshold && (!work.Probe() || !work.Probe())) return false;
            foreach (var cell in clearance)
                if (!work.Probe() || !work.Probe()) return false;
            if (!work.Probe() || !work.Probe()) return false;
            foreach (var cell in candidate.Band)
                if (cell != choice.Threshold) Change(wallClaims, cell, 1);
            foreach (var cell in clearance) Change(clearClaims, cell, 1);
            thresholds.Add(choice.Threshold);
            selected[depth] = candidate;
            depth++;
        }

        void Undo(int index)
        {
            var candidate = selected[index]!;
            var choice = candidate.Door;
            foreach (var cell in candidate.Band)
                if (cell != choice.Threshold) Change(wallClaims, cell, -1);
            foreach (var cell in new[] { choice.Threshold, choice.InsideApproach, choice.OutsideApproach })
                Change(clearClaims, cell, -1);
            thresholds.Remove(choice.Threshold);
            selected[index] = null;
        }
    }
}
