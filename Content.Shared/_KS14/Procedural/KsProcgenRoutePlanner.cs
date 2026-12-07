using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// The writable mask is the only geometry a route may excavate. Existing clean passages may be reused.
/// Explicit cardinal passage edges can add read-only transit; adjacency alone never adds their edges.
/// </summary>
public sealed class KsProcgenRouteRequest
{
    public HashSet<Vector2i> WritableCells { get; } = new();
    public HashSet<Vector2i> ExistingPassageCells { get; } = new();
    public List<Vector2i> Terminals { get; } = new();
    public List<KsProcgenRoutePassage> ReadOnlyPassages { get; } = new();
    public string? NetworkId { get; set; }
    public int MaxPassageSteps { get; set; } = 65_536;
    public int NewCellCost { get; set; } = 4;
    public int ExistingCellCost { get; set; } = 1;
    public int MaxExpandedCells { get; set; } = 100_000;
}

public enum KsProcgenRouteStatus : byte
{
    Connected,
    InvalidInput,
    NoRoute,
    BudgetExceeded,
    Cancelled,
}

public sealed class KsProcgenRouteResult
{
    public KsProcgenRouteStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public IReadOnlySet<Vector2i> ReservedCells { get; init; } = new HashSet<Vector2i>();
    public int ExpandedCells { get; init; }
    public long TotalCost { get; init; }
    public int PassageSteps { get; init; }
    public IReadOnlyList<string> UsedPassageIds { get; init; } = [];
    public IReadOnlyList<Vector2i> UnreachableTerminals { get; init; } = [];
}

/// <summary>
/// Incremental least-cost tree for required terminals. Never crosses cells outside the approved masks.
/// The caller remains responsible for validating port destinations and final actor clearance.
/// </summary>
public static partial class KsProcgenRoutePlanner
{
    private static readonly Vector2i[] CardinalOffsets =
    [
        new(1, 0),
        new(0, 1),
        new(-1, 0),
        new(0, -1),
    ];

    public static KsProcgenRouteResult Connect(KsProcgenRouteRequest request, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return new() { Status = KsProcgenRouteStatus.Cancelled,
            Issue = new("RouteCancelled", "Required route search was cancelled.") };
        if (request == null) return new() { Status = KsProcgenRouteStatus.InvalidInput,
            Issue = new("InvalidRouteRequest", "A bounded route request is required.") };
        var passageFailure = BuildPassages(request, out var passages, cancellationToken);
        if (passageFailure != null) return passageFailure;
        if (request.NewCellCost <= 0 || request.NewCellCost > 1_000 ||
            request.ExistingCellCost <= 0 || request.ExistingCellCost > 1_000 ||
            request.MaxExpandedCells <= 0 || request.MaxExpandedCells > 1_000_000 ||
            request.Terminals.Count == 0 || request.Terminals.Count > 1_000 ||
            request.Terminals.Any(cell =>
                !request.WritableCells.Contains(cell) && !request.ExistingPassageCells.Contains(cell) && !passages.Nodes.Contains(cell)))
        {
            return new KsProcgenRouteResult
            {
                Status = KsProcgenRouteStatus.InvalidInput,
                Issue = new KsProcgenIssue("InvalidRouteRequest", "Route costs, budget, or terminals are invalid."),
            };
        }

        var ordinary = new HashSet<Vector2i>(request.WritableCells);
        ordinary.UnionWith(request.ExistingPassageCells);
        var allowed = new HashSet<Vector2i>(ordinary);
        allowed.UnionWith(passages.Nodes);
        var readOnly = new HashSet<Vector2i>(request.ExistingPassageCells);
        readOnly.UnionWith(passages.Nodes.Where(cell => !request.WritableCells.Contains(cell)));
        var usedPassages = new HashSet<string>(StringComparer.Ordinal);
        var terminals = request.Terminals.Distinct().ToHashSet();
        var root = request.Terminals[0];
        var reserved = new HashSet<Vector2i>();
        var tree = new HashSet<Vector2i> { root };
        if (!readOnly.Contains(root))
            reserved.Add(root);
        var expanded = 0;
        long totalCost = 0;
        KsProcgenRouteResult Cancelled() => new()
        {
            Status = KsProcgenRouteStatus.Cancelled, Issue = new("RouteCancelled", "Required route search was cancelled."),
            ExpandedCells = expanded, PassageSteps = passages.Steps,
        };

        while (!terminals.IsSubsetOf(tree))
        {
            if (cancellationToken.IsCancellationRequested) return Cancelled();
            var frontier = new SortedSet<(long Cost, int Y, int X)>();
            var costs = new Dictionary<Vector2i, long>();
            var parents = new Dictionary<Vector2i, Vector2i>();
            foreach (var cell in KsProcgenGeometry.SortCells(tree))
            {
                if (cancellationToken.IsCancellationRequested) return Cancelled();
                costs.Add(cell, 0);
                frontier.Add((0, cell.Y, cell.X));
            }

            Vector2i? reached = null;
            while (frontier.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested) return Cancelled();
                var priority = frontier.Min;
                frontier.Remove(priority);
                var cell = new Vector2i(priority.X, priority.Y);
                if (priority.Cost != costs[cell])
                    continue;

                if (expanded >= request.MaxExpandedCells)
                {
                    return new KsProcgenRouteResult
                    {
                        Status = KsProcgenRouteStatus.BudgetExceeded,
                        Issue = new KsProcgenIssue("RouteBudgetExceeded", "Required route search exhausted its cell budget."),
                        ExpandedCells = expanded,
                        PassageSteps = passages.Steps,
                    };
                }

                expanded++;
                if (terminals.Contains(cell) && !tree.Contains(cell))
                {
                    reached = cell;
                    break;
                }

                foreach (var offset in CardinalOffsets)
                {
                    var next = cell + offset;
                    if (!allowed.Contains(next))
                        continue;
                    if (!(ordinary.Contains(cell) && ordinary.Contains(next)) && !passages.Edges.ContainsKey((cell, next)))
                        continue;

                    var edgeCost = readOnly.Contains(next)
                        ? request.ExistingCellCost
                        : request.NewCellCost;
                    var nextCost = costs[cell] + edgeCost;
                    if (costs.TryGetValue(next, out var oldCost) && oldCost <= nextCost)
                        continue;

                    costs[next] = nextCost;
                    parents[next] = cell;
                    frontier.Add((nextCost, next.Y, next.X));
                }
            }

            if (reached == null)
            {
                return new KsProcgenRouteResult
                {
                    Status = KsProcgenRouteStatus.NoRoute,
                    Issue = new KsProcgenIssue("RequiredTerminalsDisconnected", "No authorized cardinal route joins all terminals."),
                    UnreachableTerminals = KsProcgenGeometry.SortCells(terminals.Where(terminal => !costs.ContainsKey(terminal))),
                    ExpandedCells = expanded,
                    PassageSteps = passages.Steps,
                };
            }

            var pathCell = reached.Value;
            totalCost += costs[pathCell];
            while (!tree.Contains(pathCell))
            {
                if (cancellationToken.IsCancellationRequested) return Cancelled();
                tree.Add(pathCell);
                if (!readOnly.Contains(pathCell))
                    reserved.Add(pathCell);
                if (passages.Edges.TryGetValue((parents[pathCell], pathCell), out var ids)) usedPassages.UnionWith(ids);
                pathCell = parents[pathCell];
            }

        }

        if (cancellationToken.IsCancellationRequested) return Cancelled();
        var result = new KsProcgenRouteResult
        {
            Status = KsProcgenRouteStatus.Connected,
            ReservedCells = reserved,
            ExpandedCells = expanded,
            TotalCost = totalCost,
            PassageSteps = passages.Steps,
            UsedPassageIds = KsProcgenReadOnly.Copy(usedPassages.OrderBy(id => id, StringComparer.Ordinal).ToArray()),
        };
        return cancellationToken.IsCancellationRequested ? Cancelled() : result;
    }

}
