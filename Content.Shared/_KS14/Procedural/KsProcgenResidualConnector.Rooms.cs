using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public static partial class KsProcgenResidualConnector
{
    private static bool ValidateRoomPassages(IReadOnlyDictionary<Vector2i, KsProcgenCellClaim> claims,
        IReadOnlyList<KsProcgenPortGeometry> ports, IReadOnlyList<KsProcgenRoutePassage> paths, string? networkId,
        int maximumExpanded, int maximumSteps, out int expanded, out int steps, out KsProcgenResidualResult? failure, CancellationToken cancellationToken)
    {
        expanded = 0; steps = 0; failure = null;
        if (cancellationToken.IsCancellationRequested) { failure = Cancelled(expanded, steps); return false; }
        if (string.IsNullOrWhiteSpace(networkId) || networkId.Length > 256 || maximumSteps is < 0 or > 262_144)
        { failure = Invalid("InvalidRoomPassageInput", "Room transit needs a bounded single-network declaration."); return false; }
        if (paths.Count > 1024)
        { failure = Exhausted("RoutePassageBudgetExceeded", expanded, steps); return false; }
        var owners = ports.Select(port => port.RoomId).ToHashSet(StringComparer.Ordinal);
        var identities = new HashSet<string>(StringComparer.Ordinal); var inputSteps = 0;
        foreach (var path in paths)
        {
            if (cancellationToken.IsCancellationRequested) { failure = Cancelled(expanded, steps); return false; }
            if (path == null || path.NetworkId != networkId || !identities.Add(path.Id) || path.Id.StartsWith("$port/", StringComparison.Ordinal) ||
                !owners.Contains(path.OwnerId))
            { failure = Invalid("InvalidRoomPassageOwner", "Every room path must belong to this selection and network."); return false; }
            if (path.Cells.Count - 1 > maximumSteps - inputSteps)
            { failure = Exhausted("RoutePassageBudgetExceeded", expanded, steps); return false; }
            inputSteps += path.Cells.Count - 1;
            foreach (var cell in path.Cells)
            {
                if (cancellationToken.IsCancellationRequested) { failure = Cancelled(expanded, steps); return false; }
                if (!claims.TryGetValue(cell, out var claim) || claim.OwnerId != path.OwnerId ||
                    claim.Disposition is not (KsProcgenCellDisposition.Prefab or KsProcgenCellDisposition.Preserved))
                { failure = Invalid("InvalidRoomPassageClaims", "Read-only room paths cannot cross another owner or procedural/void cells."); return false; }
            }
        }
        foreach (var owner in owners.OrderBy(owner => owner, StringComparer.Ordinal))
        {
            if (cancellationToken.IsCancellationRequested) { failure = Cancelled(expanded, steps); return false; }
            if (expanded >= maximumExpanded)
            { failure = Exhausted("RouteBudgetExceeded", expanded, steps); return false; }
            var route = new KsProcgenRouteRequest { NetworkId = networkId,
                MaxExpandedCells = maximumExpanded - expanded, MaxPassageSteps = maximumSteps - steps };
            route.ReadOnlyPassages.AddRange(paths.Where(path => path.OwnerId == owner));
            route.Terminals.AddRange(ports.Where(port => port.RoomId == owner)
                .SelectMany(port => new[] { port.Threshold, port.InsideApproach }).Distinct());
            var result = KsProcgenRoutePlanner.Connect(route, cancellationToken: cancellationToken);
            expanded += result.ExpandedCells; steps += result.PassageSteps;
            if (result.Status == KsProcgenRouteStatus.Cancelled || cancellationToken.IsCancellationRequested)
            { failure = Cancelled(expanded, steps); return false; }
            if (result.Status == KsProcgenRouteStatus.Connected) continue;
            failure = result.Status == KsProcgenRouteStatus.BudgetExceeded
                ? Exhausted(result.Issue!.Code, expanded, steps)
                : new() { Status = KsProcgenResidualStatus.NoRoute,
                    Issue = new("RoomPortInteriorDisconnected", "A room's declared entrances do not connect through its own inspected paths."),
                    ExpandedCells = expanded, PassageSteps = steps };
            return false;
        }
        if (cancellationToken.IsCancellationRequested) { failure = Cancelled(expanded, steps); return false; }
        return true;
    }

    private static KsProcgenResidualResult Exhausted(string code, int expanded, int steps) => new()
    { Status = KsProcgenResidualStatus.BudgetExceeded, Issue = new(code, "Room and residual routing exhausted a shared work allowance."),
        ExpandedCells = expanded, PassageSteps = steps };
}
