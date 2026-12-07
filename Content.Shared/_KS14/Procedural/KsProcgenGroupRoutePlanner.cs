using System.Collections.Frozen;
using System.Globalization;
using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>Caller-declared inspected context. These records do not inspect live doors, actors or constants.</summary>
public sealed record KsProcgenGroupRouteContext(IReadOnlySet<Vector2i> ExistingCleanDomainCells,
    IReadOnlySet<Vector2i> CleanHostCells, IReadOnlySet<Vector2i> ExistingBlockedThresholds,
    bool HostContextComplete, bool PreservedContextComplete)
{
    /// <summary>Planning context for a fresh standalone map. No live airtightness is implied.</summary>
    public bool ExteriorIsEmptySpace { get; init; }
    /// <summary>Captured, anchored host cables that may be reused without a write.</summary>
    public IReadOnlyList<KsProcgenElectricalCable>? HostCableCandidates { get; init; }
    public IReadOnlyList<KsProcgenHostDoorReceiver> HostDoorReceivers { get; init; } = [];
}

public sealed record KsProcgenGroupRoute(string GroupId, IReadOnlyList<Vector2i> NewCells);

public sealed class KsProcgenGroupRouteSelection
{
    public KsProcgenEntranceSceneStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public KsProcgenGroupRouteResult? Accepted { get; init; }
    public int CandidateProbes { get; init; }
    public int GroupOrderProbes { get; init; }
    public int ExpandedCells { get; init; }
    public ulong SelectionHash { get; init; }
}

public sealed class KsProcgenGroupRouteResult
{
    public KsProcgenEntranceSceneStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public IReadOnlyList<KsProcgenGroupRoute> Routes { get; init; } = [];
    public IReadOnlyList<Vector2i> FloorCells { get; init; } = [];
    public IReadOnlyList<Vector2i> ProposedWallCells { get; init; } = [];
    public KsProcgenEntranceScene? Scene { get; init; }
    public KsProcgenEntranceSceneResult? Analysis { get; init; }
    public int RoutedGroups { get; init; }
    public IReadOnlyList<string> GroupOrder { get; init; } = [];
    public int ExpandedCells { get; init; }
    public ulong RouteHash { get; init; }
    public bool EngineAccessVerified => false;
}

/// <summary>
/// Greedy group-scoped cardinal trees with separating-cell reservations. Not a room packing,
/// structural wall materializer or exhaustive feasibility solver. Every failed proposal is atomic.
/// </summary>
public static partial class KsProcgenGroupRoutePlanner
{
    private static readonly Vector2i[] Steps = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    public static KsProcgenGroupRouteSelection Select(KsProcgenRequest request, KsProcgenGroupRouteContext context,
        int maximumCandidateProbes = 64, int maximumExpandedCells = 131_072, int maximumGroupOrderProbes = 64, CancellationToken cancellationToken = default)
    {
        var probes = 0;
        var expanded = 0;
        var orderProbes = 0;
        KsProcgenGroupRouteSelection Cancelled() => new()
        {
            Status = KsProcgenEntranceSceneStatus.Cancelled, Issue = new("GroupRouteCancelled", "Group routing was cancelled."),
            CandidateProbes = probes, GroupOrderProbes = orderProbes, ExpandedCells = expanded,
        };
        if (cancellationToken.IsCancellationRequested) return Cancelled();
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out var issue))
            return new() { Status = KsProcgenEntranceSceneStatus.InvalidInput, Issue = issue };
        if (shape!.EntranceContract == null || maximumCandidateProbes is < 0 or > 64 || maximumExpandedCells is < 0 or > 1_000_000 ||
            maximumGroupOrderProbes is < 0 or > 64)
            return new() { Status = KsProcgenEntranceSceneStatus.InvalidInput, Issue = new("InvalidGroupRouteSelection", "A bounded entrance contract is required.") };
        foreach (var configuration in KsProcgenEntranceConfigurationOrder.Order(shape.EntranceContract.Configurations, request.Seed, request.RequestId))
        {
            if (cancellationToken.IsCancellationRequested) return Cancelled();
            if (probes >= maximumCandidateProbes)
                return new() { Status = KsProcgenEntranceSceneStatus.BudgetExceeded,
                    Issue = new("GroupRouteProbeBudget", "Complete route proposals exhausted their probe allowance."),
                    CandidateProbes = probes, GroupOrderProbes = orderProbes, ExpandedCells = expanded };
            probes++;
            var search = Search(request, configuration.Id, context, maximumOrderProbes: maximumGroupOrderProbes - orderProbes,
                maximumExpandedCells: maximumExpandedCells - expanded, cancellationToken: cancellationToken);
            expanded += search.ExpandedCells;
            orderProbes += search.OrderProbes;
            if (cancellationToken.IsCancellationRequested) return Cancelled();
            if (search.Status == KsProcgenEntranceSceneStatus.Rejected)
                continue;
            if (search.Status != KsProcgenEntranceSceneStatus.Candidate)
                return new() { Status = search.Status, Issue = search.Issue, CandidateProbes = probes,
                    GroupOrderProbes = orderProbes, ExpandedCells = expanded };
            var proposal = search.Accepted!;
            var hash = KsProcgenStableHash.Create();
            hash.AddString("ks-procgen-group-route-selection-v2");
            hash.AddInt(request.Seed);
            hash.AddString(request.RequestId);
            hash.AddString(proposal.RouteHash.ToString(CultureInfo.InvariantCulture));
            if (cancellationToken.IsCancellationRequested) return Cancelled();
            return new() { Status = KsProcgenEntranceSceneStatus.Candidate, Accepted = proposal,
                CandidateProbes = probes, GroupOrderProbes = orderProbes, ExpandedCells = expanded, SelectionHash = hash.Value };
        }
        if (cancellationToken.IsCancellationRequested) return Cancelled();
        return new() { Status = KsProcgenEntranceSceneStatus.Rejected, Issue = new("NoGroupRouteProposal", "No attempted greedy route proposal validated."),
            CandidateProbes = probes, GroupOrderProbes = orderProbes, ExpandedCells = expanded };
    }

    public static KsProcgenGroupRouteResult Plan(KsProcgenRequest request, string configurationId,
        KsProcgenGroupRouteContext context, int maximumExpandedCells = 131_072, IReadOnlyList<string>? groupOrder = null,
        CancellationToken cancellationToken = default)
    {
        var expanded = 0;
        var routed = 0;
        KsProcgenGroupRouteResult Fail(KsProcgenEntranceSceneStatus status, string code)
        {
            if (cancellationToken.IsCancellationRequested)
            { status = KsProcgenEntranceSceneStatus.Cancelled; code = "GroupRouteCancelled"; }
            return new()
            {
                Status = status, Issue = new(code, $"No atomic group-route proposal for configuration '{configurationId}'."),
                ExpandedCells = expanded, RoutedGroups = routed,
            };
        }
        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out var issue))
            return new() { Status = KsProcgenEntranceSceneStatus.InvalidInput, Issue = issue };
        var configuration = shape!.EntranceContract?.Configurations.SingleOrDefault(configuration => configuration.Id == configurationId);
        if (configuration == null || configuration.Weight <= 0f || context == null ||
            context.ExistingCleanDomainCells == null || context.CleanHostCells == null || context.ExistingBlockedThresholds == null ||
            maximumExpandedCells is < 0 or > 1_000_000 || context.ExistingCleanDomainCells.Count > 65_536 ||
            context.CleanHostCells.Count > 65_536 || context.ExistingBlockedThresholds.Count > 65_536 ||
            context.ExistingCleanDomainCells.Any(cell => !shape.ContainsPreserved(cell)) ||
            context.CleanHostCells.Any(cell => shape.ContainsTarget(cell) || !ValidCell(cell)) ||
            context.ExistingBlockedThresholds.Any(cell => !ValidCell(cell) || context.CleanHostCells.Contains(cell) ||
                context.ExistingCleanDomainCells.Contains(cell)))
            return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "InvalidGroupRouteContext");
        if (request.Mode != KsProcgenMode.Procedural || request.GeometryMode != KsProcgenGeometryMode.Footprint)
            return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "UnsupportedGroupRouteGeometry");
        if (shape.PreservedCells.Count != 0 && !context.PreservedContextComplete)
            return Fail(KsProcgenEntranceSceneStatus.Rejected, "IncompleteGroupRoutePreservedContext");
        if (configuration.Groups.Count > 64)
            return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupRouteGroupBudget");
        var groupsById = configuration.Groups.ToDictionary(group => group.Id, StringComparer.Ordinal);
        if (groupOrder != null && (groupOrder.Count != configuration.Groups.Count ||
            groupOrder.Any(id => id == null || !groupsById.ContainsKey(id)) ||
            groupOrder.Distinct(StringComparer.Ordinal).Count() != groupOrder.Count))
            return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "InvalidGroupRouteOrder");
        var orderedGroups = groupOrder == null ? configuration.Groups : groupOrder.Select(id => groupsById[id]).ToArray();
        var ports = shape.Entrances.ToDictionary(entrance => entrance.PortId, StringComparer.Ordinal);
        var terminals = new Dictionary<string, HashSet<Vector2i>>(StringComparer.Ordinal);
        foreach (var group in configuration.Groups)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
            var cells = group.Ports.SelectMany(port => ports[port].InsideApproach)
                .Concat(group.Ports.SelectMany(port => ports[port].ThresholdCells).Where(shape.ContainsTarget))
                .Concat(group.RootCells).ToHashSet();
            if (cells.Count > 1000)
                return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupRouteTerminalBudget");
            terminals.Add(group.Id, cells);
        }
        if (request.RootCells.Any(cell => !terminals.Values.Any(cells => cells.Contains(cell))))
            return Fail(KsProcgenEntranceSceneStatus.Rejected, "UnassignedGroupRouteRoot");
        var exact = configuration.Mode == KsProcgenEntranceConnectionMode.ExactComponents;
        var terminalOwner = new Dictionary<Vector2i, string>();
        if (exact)
        {
            foreach (var (groupId, cells) in terminals)
            foreach (var cell in cells)
            {
                if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
                if (terminalOwner.TryGetValue(cell, out var owner) && owner != groupId ||
                    Steps.Any(step => terminalOwner.TryGetValue(cell + step, out var adjacent) && adjacent != groupId))
                    return Fail(KsProcgenEntranceSceneStatus.Rejected, "InseparableGroupRouteTerminals");
                terminalOwner[cell] = groupId;
            }
        }
        var existing = context.ExistingCleanDomainCells.ToHashSet();
        if (existing.Count > maximumExpandedCells)
            return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupRouteExpansionBudget");
        var existingOwner = new Dictionary<Vector2i, string>();
        if (exact)
        {
            var inspection = new KsProcgenPartitionWorkBudget(maximumExpandedCells: existing.Count,
                maximumSeamProbes: 0, cancellationToken: cancellationToken);
            var inspected = inspection.TryConnectedComponents(existing, out var components);
            expanded += inspection.ExpandedCells;
            if (!inspected) return Fail(inspection.ExhaustedCode == "PartitionCancelled" ?
                KsProcgenEntranceSceneStatus.Cancelled : KsProcgenEntranceSceneStatus.BudgetExceeded,
                inspection.ExhaustedCode ?? "GroupRouteExpansionBudget");
            foreach (var component in components)
            {
                var owners = terminals.Where(pair => component.Any(pair.Value.Contains)).Select(pair => pair.Key).ToArray();
                if (owners.Length != 1)
                    return Fail(KsProcgenEntranceSceneStatus.Rejected, owners.Length == 0 ?
                        "UnassignedExistingGroupPassage" : "PreservedGroupPassageJoinsNetworks");
                foreach (var cell in component)
                    existingOwner.Add(cell, owners[0]);
            }
        }
        else expanded += existing.Count;
        var blocked = context.ExistingBlockedThresholds.ToHashSet();
        foreach (var portId in configuration.SealedPorts)
        foreach (var threshold in ports[portId].ThresholdCells)
        {
            if (blocked.Contains(threshold))
                continue;
            if (!shape.ContainsTarget(threshold) || !shape.CanWrite(threshold))
                return Fail(KsProcgenEntranceSceneStatus.Rejected, "GroupRouteSealingOutsideWriteBounds");
            blocked.Add(threshold);
        }
        if (terminals.Values.Any(cells => cells.Overlaps(blocked)))
            return Fail(KsProcgenEntranceSceneStatus.Rejected, "BlockedGroupRouteTerminal");
        var writable = shape.TargetCells.Where(shape.CanWrite).Where(cell => !blocked.Contains(cell)).ToHashSet();
        var floor = existing.ToHashSet();
        var claims = new Dictionary<Vector2i, string>();
        var routes = new List<KsProcgenGroupRoute>();
        foreach (var group in orderedGroups)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
            var forbidden = new HashSet<Vector2i>();
            if (exact)
            {
                foreach (var cell in terminalOwner.Where(pair => pair.Value != group.Id).Select(pair => pair.Key)
                             .Concat(existingOwner.Where(pair => pair.Value != group.Id).Select(pair => pair.Key))
                             .Concat(claims.Where(pair => pair.Value != group.Id).Select(pair => pair.Key)))
                {
                    if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
                    forbidden.Add(cell);
                    foreach (var step in Steps)
                        forbidden.Add(cell + step);
                }
            }
            var routeRequest = new KsProcgenRouteRequest();
            routeRequest.WritableCells.UnionWith(writable.Where(cell => !forbidden.Contains(cell)));
            routeRequest.ExistingPassageCells.UnionWith(exact ?
                existing.Where(cell => existingOwner[cell] == group.Id && !forbidden.Contains(cell)) : floor);
            routeRequest.Terminals.AddRange(KsProcgenGeometry.SortCells(terminals[group.Id]));
            if (routeRequest.Terminals.Any(cell => !routeRequest.WritableCells.Contains(cell) && !routeRequest.ExistingPassageCells.Contains(cell)))
                return Fail(KsProcgenEntranceSceneStatus.Rejected, "ForbiddenGroupRouteTerminal");
            if (routeRequest.Terminals.Count > 1 && expanded >= maximumExpandedCells)
                return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupRouteExpansionBudget");
            routeRequest.MaxExpandedCells = Math.Max(1, maximumExpandedCells - expanded);
            var route = KsProcgenRoutePlanner.Connect(routeRequest, cancellationToken: cancellationToken);
            expanded += route.ExpandedCells;
            if (route.Status == KsProcgenRouteStatus.Cancelled)
                return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
            if (route.Status != KsProcgenRouteStatus.Connected)
                return Fail(route.Status == KsProcgenRouteStatus.BudgetExceeded ? KsProcgenEntranceSceneStatus.BudgetExceeded :
                    KsProcgenEntranceSceneStatus.Rejected, route.Status == KsProcgenRouteStatus.BudgetExceeded ?
                    "GroupRouteExpansionBudget" : "NoGroupRouteProposal");
            var newCells = route.ReservedCells.Where(cell => !floor.Contains(cell)).ToHashSet();
            foreach (var cell in newCells)
                claims.Add(cell, group.Id);
            floor.UnionWith(route.ReservedCells);
            routes.Add(new(group.Id, KsProcgenGeometry.SortCells(newCells).ToReadOnlyList()));
            routed++;
        }
        var scene = new KsProcgenEntranceScene(floor.ToFrozenSet(), context.CleanHostCells.ToFrozenSet(), blocked.ToFrozenSet(),
            context.HostContextComplete);
        var analysis = KsProcgenEntranceSceneAnalyzer.AnalyzeNormalized(shape, request.ConnectivityPolicy, request.RootCells,
            configurationId, scene, Math.Min(131_072, maximumExpandedCells - expanded), cancellationToken: cancellationToken);
        expanded += analysis.ExpandedCells;
        if (analysis.Status != KsProcgenEntranceSceneStatus.Candidate)
            return new() { Status = analysis.Status, Issue = analysis.Issue, ExpandedCells = expanded, RoutedGroups = routed };
        var walls = shape.TargetCells.Where(cell => shape.CanWrite(cell) && !floor.Contains(cell)).ToList();
        var hash = KsProcgenStableHash.Create();
        hash.AddString("ks-procgen-group-route-v2");
        hash.AddString(analysis.SceneHash.ToString(CultureInfo.InvariantCulture));
        hash.AddInt(context.PreservedContextComplete ? 1 : 0);
        foreach (var group in orderedGroups)
            hash.AddString(group.Id);
        foreach (var route in routes)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
            hash.AddString(route.GroupId);
            hash.AddInt(route.NewCells.Count);
            foreach (var cell in route.NewCells)
            {
                if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
                hash.AddInt(cell.X);
                hash.AddInt(cell.Y);
            }
        }
        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled");
        var result = new KsProcgenGroupRouteResult
        {
            Status = KsProcgenEntranceSceneStatus.Candidate, Scene = scene, Analysis = analysis, Routes = routes.ToReadOnlyList(),
            FloorCells = KsProcgenGeometry.SortCells(floor).ToReadOnlyList(),
            ProposedWallCells = KsProcgenGeometry.SortCells(walls).ToReadOnlyList(),
            ExpandedCells = expanded, RoutedGroups = routed, RouteHash = hash.Value,
            GroupOrder = orderedGroups.Select(group => group.Id).ToReadOnlyList(),
        };
        return cancellationToken.IsCancellationRequested ? Fail(KsProcgenEntranceSceneStatus.Cancelled, "GroupRouteCancelled") : result;
    }

    private static bool ValidCell(Vector2i cell) => Math.Abs((long) cell.X) <= 1_000_000 && Math.Abs((long) cell.Y) <= 1_000_000;
}
