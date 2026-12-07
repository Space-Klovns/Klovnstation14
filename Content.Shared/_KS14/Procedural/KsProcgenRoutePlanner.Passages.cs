using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public static partial class KsProcgenRoutePlanner
{
    private sealed class PassageGraph
    {
        public readonly HashSet<Vector2i> Nodes = new();
        public readonly Dictionary<(Vector2i From, Vector2i To), HashSet<string>> Edges = new();
        public int Steps;
    }

    private static KsProcgenRouteResult? BuildPassages(KsProcgenRouteRequest request, out PassageGraph graph, CancellationToken cancellationToken)
    {
        graph = new();
        var built = graph;
        KsProcgenRouteResult Fail(KsProcgenRouteStatus status, string code, int steps) => new()
        { Status = status, Issue = new(code, "Read-only route transit declarations are invalid or exceed their shared allowance."), PassageSteps = steps };
        if (request.MaxPassageSteps is < 0 or > 262_144)
            return Fail(KsProcgenRouteStatus.InvalidInput, "InvalidRoutePassageBudget", 0);
        if (request.ReadOnlyPassages.Count > 1024)
            return Fail(KsProcgenRouteStatus.BudgetExceeded, "RoutePassageBudgetExceeded", 0);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var passage in request.ReadOnlyPassages)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenRouteStatus.Cancelled, "RouteCancelled", graph.Steps);
            if (passage == null || string.IsNullOrWhiteSpace(request.NetworkId) || request.NetworkId.Length > 256 ||
                passage.NetworkId != request.NetworkId || !ids.Add(passage.Id))
                return Fail(KsProcgenRouteStatus.InvalidInput, "InvalidRoutePassageNetwork", graph.Steps);
            var steps = passage.Cells.Count - 1;
            if (steps > request.MaxPassageSteps - graph.Steps)
                return Fail(KsProcgenRouteStatus.BudgetExceeded, "RoutePassageBudgetExceeded", graph.Steps);
            graph.Steps += steps;
            foreach (var cell in passage.Cells)
            {
                if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenRouteStatus.Cancelled, "RouteCancelled", graph.Steps);
                graph.Nodes.Add(cell);
            }
            for (var index = 1; index < passage.Cells.Count; index++)
            {
                if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenRouteStatus.Cancelled, "RouteCancelled", graph.Steps);
                Add(passage.Cells[index - 1], passage.Cells[index], passage.Id);
                Add(passage.Cells[index], passage.Cells[index - 1], passage.Id);
            }
        }
        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenRouteStatus.Cancelled, "RouteCancelled", graph.Steps);
        return null;

        void Add(Vector2i from, Vector2i to, string id)
        {
            if (!built.Edges.TryGetValue((from, to), out var edgeIds)) built.Edges.Add((from, to), edgeIds = new(StringComparer.Ordinal));
            edgeIds.Add(id);
        }
    }
}
