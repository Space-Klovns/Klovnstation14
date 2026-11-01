using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public enum KsProcgenResidualStatus : byte
{
    PreliminaryReady,
    InvalidInput,
    PortLandingUnavailable,
    NoRoute,
    BudgetExceeded,
}

/// <summary>
/// Preliminary connection geometry. Direct port pairs still require real door and actor validation.
/// </summary>
public sealed class KsProcgenResidualResult
{
    public KsProcgenResidualStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public IReadOnlySet<Vector2i> ReservedPassageCells { get; init; } = new HashSet<Vector2i>();
    public IReadOnlyList<(string First, string Second)> DirectPortPairs { get; init; } = [];
    public IReadOnlyList<string> UnreachablePortIds { get; init; } = [];
    public int ExpandedCells { get; init; }
    public int PassageSteps { get; init; }
    public IReadOnlyList<string> UsedRoomPassageIds { get; init; } = [];
}

/// <summary>
/// Binds selected room ports to procedural residual claims without excavating prefab or preserved cells.
/// Explicit existing passages must have been inspected by the caller. This is not final access validation.
/// </summary>
public static partial class KsProcgenResidualConnector
{
    public static KsProcgenResidualResult Connect(
        KsProcgenNormalizedShape shape,
        KsProcgenPackingResult packing,
        IReadOnlyList<Vector2i> roots,
        IReadOnlySet<Vector2i> inspectedExistingPassages,
        int maxExpandedCells = 100_000,
        bool requireAllProceduralConnected = false)
        => ConnectCore(shape, packing, roots, inspectedExistingPassages, maxExpandedCells,
            requireAllProceduralConnected, null, null, 0);

    /// <summary>
    /// Single-network preliminary routing through caller-inspected room paths. Room paths grant
    /// no writes; declared port steps still require native exterior/door validation after composition.
    /// Entrance partitions require the group-aware planner and cannot use this single-network entry.
    /// </summary>
    public static KsProcgenResidualResult ConnectThroughRooms(KsProcgenNormalizedShape shape,
        KsProcgenPackingResult packing, IReadOnlyList<Vector2i> roots, IReadOnlySet<Vector2i> inspectedExistingPassages,
        IReadOnlyList<KsProcgenRoutePassage> inspectedRoomPassages, string networkId,
        int maxExpandedCells = 100_000, int maxPassageSteps = 65_536)
        => inspectedRoomPassages == null
            ? Invalid("InvalidRoomPassageInput", "Room transit requires an explicit inspected path collection.")
            : ConnectCore(shape, packing, roots, inspectedExistingPassages, maxExpandedCells,
                false, inspectedRoomPassages, networkId, maxPassageSteps);

    private static KsProcgenResidualResult ConnectCore(KsProcgenNormalizedShape shape,
        KsProcgenPackingResult packing, IReadOnlyList<Vector2i> roots, IReadOnlySet<Vector2i> inspectedExistingPassages,
        int maxExpandedCells, bool requireAllProceduralConnected, IReadOnlyList<KsProcgenRoutePassage>? roomPassages,
        string? networkId, int maxPassageSteps)
    {
        if (shape.EntranceContract != null)
            return Invalid("UnsupportedEntranceAwareResidual", "Legacy residual routing cannot consume declared entrance groups.");
        if (packing.Status != KsProcgenPackingStatus.GeometryReady ||
            maxExpandedCells <= 0 || maxExpandedCells > 1_000_000 ||
            roots.Any(root => !shape.ContainsTarget(root)) ||
            inspectedExistingPassages.Any(cell => !shape.ContainsTarget(cell)) ||
            packing.CellClaims.Count != shape.TargetCells.Count)
            return Invalid("InvalidResidualInput", "The shape, packing result, roots, or passage mask is invalid.");

        var claims = new Dictionary<Vector2i, KsProcgenCellClaim>();
        var writable = new HashSet<Vector2i>();
        foreach (var (cell, claim) in packing.CellClaims)
        {
            if (!shape.ContainsTarget(cell) || !claims.TryAdd(cell, claim))
                return Invalid("InvalidResidualClaims", "The packing result has missing or duplicate cell claims.");

            if (claim.Disposition == KsProcgenCellDisposition.ProceduralFloor)
                writable.Add(cell);
        }

        var ports = packing.Placements.SelectMany(placement => placement.Ports)
            .Concat(shape.ConstantRegions.SelectMany(region => region.Ports))
            .OrderBy(port => port.Id, StringComparer.Ordinal).ToArray();
        var portIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in ports)
        {
            if (!portIds.Add(port.Id) ||
                !claims.TryGetValue(port.Threshold, out var thresholdClaim) ||
                !claims.TryGetValue(port.InsideApproach, out var insideClaim) ||
                thresholdClaim.OwnerId != port.RoomId || insideClaim.OwnerId != port.RoomId)
                return Invalid("InvalidPlacedPort", $"Placed port {port.Id} does not belong to its room claims.");
        }

        var passageWork = 0; var roomExpanded = 0;
        if (roomPassages != null && !ValidateRoomPassages(claims, ports, roomPassages, networkId,
                maxExpandedCells, maxPassageSteps, out roomExpanded, out passageWork, out var roomFailure))
            return roomFailure!;

        var pairs = new List<(string First, string Second)>();
        var pairedIds = new HashSet<string>(StringComparer.Ordinal);
        var terminals = new List<Vector2i>(roots);
        foreach (var port in ports)
        {
            if (pairedIds.Contains(port.Id))
                continue;

            var matches = ports.Where(other =>
                other.Id != port.Id && !pairedIds.Contains(other.Id) &&
                other.Threshold == port.OutsideApproach &&
                other.OutsideApproach == port.Threshold &&
                other.OutwardNormal == -port.OutwardNormal).ToArray();
            if (matches.Length > 1)
            {
                return new KsProcgenResidualResult
                {
                    Status = KsProcgenResidualStatus.PortLandingUnavailable,
                    Issue = new KsProcgenIssue("AmbiguousPortMatch",
                        $"Port {port.Id} has more than one opposite direct partner."),
                    UnreachablePortIds = new[] { port.Id },
                };
            }

            if (matches.Length == 1)
            {
                var match = matches[0];
                pairedIds.Add(port.Id);
                pairedIds.Add(match.Id);
                pairs.Add((port.Id, match.Id));
                continue;
            }

            if (writable.Contains(port.OutsideApproach) ||
                inspectedExistingPassages.Contains(port.OutsideApproach))
            {
                terminals.Add(port.OutsideApproach);
                continue;
            }

            return new KsProcgenResidualResult
            {
                Status = KsProcgenResidualStatus.PortLandingUnavailable,
                Issue = new KsProcgenIssue("PortLandingUnavailable",
                    $"Port {port.Id} faces a nonprocedural cell without exactly one opposite matched port."),
                UnreachablePortIds = new[] { port.Id },
            };
        }

        var transitNodes = roomPassages?.SelectMany(path => path.Cells).ToHashSet() ?? new HashSet<Vector2i>();
        if (terminals.Any(cell => !writable.Contains(cell) && !inspectedExistingPassages.Contains(cell) && !transitNodes.Contains(cell)))
            return Invalid("RootPassageUnavailable", "A required root is not in a procedural or inspected passage cell.");

        if (requireAllProceduralConnected)
        {
            var allowed = new HashSet<Vector2i>(writable);
            allowed.UnionWith(inspectedExistingPassages);
            if (KsProcgenGeometry.ConnectedComponents(allowed).Count > 1)
            {
                return new KsProcgenResidualResult
                {
                    Status = KsProcgenResidualStatus.NoRoute,
                    Issue = new KsProcgenIssue("DisconnectedProceduralFloor",
                        "Pure procedural floor cannot form one cardinal network."),
                };
            }
        }

        if (roomPassages != null)
            terminals.AddRange(ports.SelectMany(port => new[] { port.Threshold, port.InsideApproach }));
        if (terminals.Count == 0)
        {
            return new KsProcgenResidualResult
            {
                Status = KsProcgenResidualStatus.PreliminaryReady,
                DirectPortPairs = pairs,
            };
        }

        if (roomExpanded >= maxExpandedCells)
            return new() { Status = KsProcgenResidualStatus.BudgetExceeded,
                Issue = new("RouteBudgetExceeded", "Room connectivity exhausted the shared route allowance."),
                ExpandedCells = roomExpanded, PassageSteps = passageWork };
        var route = new KsProcgenRouteRequest { MaxExpandedCells = maxExpandedCells - roomExpanded };
        route.WritableCells.UnionWith(writable);
        route.ExistingPassageCells.UnionWith(inspectedExistingPassages);
        route.Terminals.AddRange(terminals);
        if (roomPassages != null)
        {
            route.NetworkId = networkId; route.MaxPassageSteps = maxPassageSteps - passageWork;
            route.ReadOnlyPassages.AddRange(roomPassages);
            foreach (var port in ports)
            {
                if (!KsProcgenRoutePassage.TryCreate("$port/" + port.Id, port.RoomId, networkId!,
                        new[] { port.Threshold, port.OutsideApproach }, out var boundary, out var boundaryIssue))
                    return Invalid(boundaryIssue!.Code, boundaryIssue.Message);
                route.ReadOnlyPassages.Add(boundary!);
            }
        }
        var routed = KsProcgenRoutePlanner.Connect(route);
        if (routed.Status == KsProcgenRouteStatus.Connected)
        {
            return new KsProcgenResidualResult
            {
                Status = KsProcgenResidualStatus.PreliminaryReady,
                ReservedPassageCells = routed.ReservedCells,
                DirectPortPairs = pairs,
                ExpandedCells = roomExpanded + routed.ExpandedCells,
                PassageSteps = passageWork + routed.PassageSteps,
                UsedRoomPassageIds = routed.UsedPassageIds,
            };
        }

        var unreachable = new List<string>();
        if (routed.Status == KsProcgenRouteStatus.NoRoute && roomPassages != null)
        {
            var disconnected = routed.UnreachableTerminals.ToHashSet();
            unreachable.AddRange(ports.Where(port => disconnected.Contains(port.OutsideApproach) ||
                disconnected.Contains(port.Threshold) || disconnected.Contains(port.InsideApproach)).Select(port => port.Id));
        }
        else if (routed.Status == KsProcgenRouteStatus.NoRoute)
        {
            var allowed = new HashSet<Vector2i>(writable);
            allowed.UnionWith(inspectedExistingPassages);
            var components = KsProcgenGeometry.ConnectedComponents(allowed);
            var rootComponent = components.FirstOrDefault(component => component.Contains(terminals[0]));
            foreach (var port in ports)
            {
                if (!pairedIds.Contains(port.Id) &&
                    (rootComponent == null || !rootComponent.Contains(port.OutsideApproach)))
                    unreachable.Add(port.Id);
            }
        }

        return new KsProcgenResidualResult
        {
            Status = routed.Status == KsProcgenRouteStatus.BudgetExceeded
                ? KsProcgenResidualStatus.BudgetExceeded
                : KsProcgenResidualStatus.NoRoute,
            Issue = routed.Issue,
            DirectPortPairs = pairs,
            UnreachablePortIds = unreachable,
            ExpandedCells = roomExpanded + routed.ExpandedCells,
            PassageSteps = passageWork + routed.PassageSteps,
        };
    }

    private static KsProcgenResidualResult Invalid(string code, string message) => new()
    {
        Status = KsProcgenResidualStatus.InvalidInput,
        Issue = new KsProcgenIssue(code, message),
    };
}
