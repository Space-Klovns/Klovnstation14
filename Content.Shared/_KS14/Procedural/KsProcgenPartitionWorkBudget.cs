using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// Shared partition work across networks and failed merge attempts. Graph work counts dequeued
/// cells, connected-strategy tree/area scans, and prepaid forward/reverse branch-state visits; seam probes count ownership cells, cardinal interface queries, interface edges, door
/// candidates, joint seam prefix checks and prepaid forward/reverse state visits, complete
/// configuration materialization and accepted door approach checks. Allocation and sorting are bounded separately.
/// </summary>
public sealed class KsProcgenPartitionWorkBudget
{
    public const int SubdivisionPolicyVersion = 8;
    private static readonly Vector2i[] Cardinal = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    private readonly CancellationToken _cancellationToken;
    public int MaximumExpandedCells { get; }
    public int MaximumSeamProbes { get; }
    public int ExpandedCells { get; private set; }
    public int SeamProbes { get; private set; }
    public string? ExhaustedCode { get; private set; }
    /// <summary>Shared strip-width, irregular-cut, quota-fit and connected-strategy choice allowance.</summary>
    public int MaximumSubdivisionProbes { get; }
    public int MaximumSubdivisionLayouts { get; }
    /// <summary>Per-tree charged graph/probe work or checkpoints before another tree receives a turn.</summary>
    public int MaximumSubdivisionSliceWork { get; }
    public int SubdivisionProbes { get; private set; }
    public bool SubdivisionSearchTruncated { get; private set; }
    public int SubdivisionTruncations { get; private set; }

    public KsProcgenPartitionWorkBudget(int maximumExpandedCells = 262_144, int maximumSeamProbes = 262_144,
        int maximumSubdivisionProbes = 4096, int maximumSubdivisionLayouts = 8, CancellationToken cancellationToken = default,
        int maximumSubdivisionSliceWork = 4096)
    {
        if (maximumExpandedCells is < 0 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(maximumExpandedCells));
        if (maximumSeamProbes is < 0 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(maximumSeamProbes));
        if (maximumSubdivisionProbes is < 0 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(maximumSubdivisionProbes));
        if (maximumSubdivisionLayouts is < 1 or > 64)
            throw new ArgumentOutOfRangeException(nameof(maximumSubdivisionLayouts));
        if (maximumSubdivisionSliceWork is < 1 or > 65_536)
            throw new ArgumentOutOfRangeException(nameof(maximumSubdivisionSliceWork));
        _cancellationToken = cancellationToken;
        MaximumExpandedCells = maximumExpandedCells;
        MaximumSeamProbes = maximumSeamProbes;
        MaximumSubdivisionProbes = maximumSubdivisionProbes;
        MaximumSubdivisionLayouts = maximumSubdivisionLayouts;
        MaximumSubdivisionSliceWork = maximumSubdivisionSliceWork;
    }

    internal bool CheckActive()
    {
        if (ExhaustedCode != null) return false;
        if (!_cancellationToken.IsCancellationRequested) return true;
        ExhaustedCode = "PartitionCancelled";
        return false;
    }

    internal bool Expand()
    {
        if (!CheckActive()) return false;
        if (ExpandedCells >= MaximumExpandedCells)
        { ExhaustedCode = "PartitionExpansionBudget"; return false; }
        ExpandedCells++;
        return true;
    }

    internal bool SubdivisionProbe()
    {
        if (!CheckActive()) return false;
        if (SubdivisionProbes >= MaximumSubdivisionProbes)
        { TruncateSubdivision(); return false; }
        SubdivisionProbes++;
        return true;
    }

    internal void TruncateSubdivision()
    { SubdivisionSearchTruncated = true; SubdivisionTruncations++; }

    internal bool Probe()
    {
        if (!CheckActive())
            return false;
        if (SeamProbes >= MaximumSeamProbes)
        {
            ExhaustedCode = "PartitionSeamProbeBudget";
            return false;
        }
        SeamProbes++;
        return true;
    }

    internal bool TryConnectedComponents(IReadOnlySet<Vector2i> cells,
        out IReadOnlyList<IReadOnlyList<Vector2i>> components)
    {
        components = [];
        if (!CheckActive())
            return false;
        var result = new List<IReadOnlyList<Vector2i>>();
        var visited = new HashSet<Vector2i>();
        foreach (var start in KsProcgenGeometry.SortCells(cells))
        {
            if (!visited.Add(start))
                continue;
            var component = new List<Vector2i>();
            var queue = new Queue<Vector2i>();
            queue.Enqueue(start);
            while (queue.TryDequeue(out var cell))
            {
                if (!Expand()) return false;
                component.Add(cell);
                foreach (var offset in Cardinal)
                {
                    var next = cell + offset;
                    if (cells.Contains(next) && visited.Add(next))
                        queue.Enqueue(next);
                }
            }
            result.Add(KsProcgenGeometry.SortCells(component));
        }
        components = KsProcgenReadOnly.Copy(result);
        return true;
    }
}
