using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

internal static partial class KsProcgenSizeGoalSubdivision
{
    /// <summary>Bucket each source cell once, instead of rescanning the mask for every room.</summary>
    internal static bool TryBuildStripZones(string networkId, IReadOnlyList<Vector2i> cells,
        IReadOnlyList<KsProcgenRoomSizeGoal> goals, bool acrossX, bool reflected, int minimum,
        int[] cuts, KsProcgenPartitionWorkBudget? work, out IReadOnlyList<KsProcgenZone> zones)
    {
        zones = [];
        var buckets = goals.Select(_ => new List<Vector2i>()).ToArray();
        foreach (var cell in cells)
        {
            if (work != null && !work.Expand()) return false;
            var coordinate = (acrossX ? cell.X : cell.Y) - minimum;
            if (reflected) coordinate = cuts[^1] - 1 - coordinate;
            var boundary = Array.BinarySearch(cuts, coordinate);
            var index = boundary >= 0 ? boundary : ~boundary - 1;
            if (index < 0 || index >= buckets.Length) return false;
            buckets[index].Add(cell);
        }
        var result = new List<KsProcgenZone>();
        for (var index = 0; index < buckets.Length; index++)
        {
            if (work != null && !work.CheckActive()) return false;
            var spatialIndex = reflected ? buckets.Length - 1 - index : index;
            result.Add(new($"{networkId}/SizeGoal/{spatialIndex:D3}", KsProcgenZoneKind.RoomProposal,
                KsProcgenGeometry.SortCells(buckets[index]), SizeGoalId: goals[index].Id));
        }
        zones = result.OrderBy(zone => zone.Id, StringComparer.Ordinal).ToReadOnlyList();
        return true;
    }
}
