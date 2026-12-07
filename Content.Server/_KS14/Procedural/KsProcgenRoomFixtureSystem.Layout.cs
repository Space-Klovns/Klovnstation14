using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenSourceConnectivityBudgets
{
    public int MaximumFixturePairs { get; init; } = 16_384;
    public int MaximumScannedEntities { get; init; } = 131_072;
    public int MaximumExpandedCells { get; init; } = 65_536;
    public int MaximumFloorProbes { get; init; } = 65_536;
    public int MaximumReferenceReadbackWork { get; init; } = KsProcgenReferenceReadbackWork.DefaultMaximum;
    public int MaximumWitnessSteps { get; init; } = 65_536;
    public int MaximumRouteExpandedCells { get; init; } = 100_000;
    public int MaximumRoutePassageSteps { get; init; } = 65_536;
}

/// <summary>Whole-source interior observations and preliminary residual routes, never a published map.</summary>
internal sealed record KsProcgenSourceConnectivityReport(KsProcgenRoomFixtureReport Observation)
{
    public int ObservedRooms { get; init; }
    public IReadOnlyList<KsProcgenRoutePassage> RoomPassages { get; init; } = [];
    public KsProcgenResidualResult? Routing { get; init; }
    public bool EngineAccessVerified => false;
    public bool ResidualMaterialized => false;
    public bool Published => false;
}

public sealed partial class KsProcgenRoomFixtureSystem
{
    /// <summary>
    /// One fresh source-scene read, then room-scoped sweeps with shared native allowances. Cached
    /// shapes stay private to this synchronous operation; they never become a reusable certificate.
    /// Zero-port copies need explicit decorative classification before this whole-layout gate can
    /// accept them. Outside transitions, semantic one-tile width, doors and hulls remain unverified.
    /// </summary>
    internal KsProcgenSourceConnectivityReport InspectSourceLayoutConnectivity(KsProcgenSourceStage stage,
        EntityUid actorUid, string networkId, KsProcgenSourceConnectivityBudgets? budgets = null)
    {
        budgets ??= new();
        var work = new Work(budgets.MaximumFixturePairs, budgets.MaximumScannedEntities,
            budgets.MaximumExpandedCells, budgets.MaximumFloorProbes,
            maximumReferenceReadbackWork: budgets.MaximumReferenceReadbackWork, sourceWork: stage?.SourceWork);
        var witnessSteps = 0; var rooms = 0;
        KsProcgenSourceConnectivityReport Fail(string reason, KsProcgenRoomFixtureStatus? status = null,
            KsProcgenResidualResult? routing = null, KsProcgenRoomFixtureReport? doorDetails = null)
        {
            var observation = work.Report(reason) with
            {
                WitnessSteps = witnessSteps,
                Doors = doorDetails?.Doors ?? [],
                ConditionalDoorPaths = doorDetails?.ConditionalDoorPaths ?? [],
            };
            if (status != null) observation = observation with { Status = status.Value };
            return new(observation) { ObservedRooms = rooms, Routing = routing };
        }
        if (!ValidBudget(work) || budgets.MaximumWitnessSteps is < 0 or > 262_144 ||
            budgets.MaximumRouteExpandedCells is < 1 or > 1_000_000 || budgets.MaximumRoutePassageSteps is < 0 or > 262_144)
            return Fail("InvalidSourceLayoutConnectivityBudget");
        if (stage == null || string.IsNullOrWhiteSpace(networkId) || networkId.Length > 256)
            return Fail("InvalidSourceLayoutConnectivityInput");
        var floor = stage.Connectivity.CellClaims.Where(entry => entry.Claim.Disposition is
                KsProcgenCellDisposition.Prefab or KsProcgenCellDisposition.Preserved)
            .Select(entry => entry.Cell).ToHashSet();
        var wholeView = new SceneView(stage, stage.GridUid, floor, new HashSet<Vector2i>(), new HashSet<EntityUid>());
        if (!TryScene(wholeView, work, out var scene, out var issue)) return Fail(issue!);
        if (stage.Rooms.Count == 0) return Fail("UnsupportedSourceLayoutNoRooms");
        if (stage.Rooms.Any(room => room.Ports.Count == 0)) return Fail("UnsupportedSourceLayoutUnclassifiedRoom");
        var paths = new List<KsProcgenRoutePassage>();
        foreach (var room in stage.Rooms.OrderBy(room => room.OwnerId, StringComparer.Ordinal))
        {
            if (!TrySourceRoomView(stage, room.OwnerId, out var view, out var root, out var portTerminals))
                return Fail("InvalidSourceRoomPorts");
            var terminals = portTerminals.Concat(stage.Connectivity.Roots.Where(view!.Floor.Contains)).Distinct().ToArray();
            var remaining = new Work(budgets.MaximumFixturePairs - work.FixturePairs, budgets.MaximumScannedEntities,
                budgets.MaximumExpandedCells - work.ExpandedCells, budgets.MaximumFloorProbes - work.FloorProbes,
                sourceWork: stage.SourceWork);
            var maximumWitnessSteps = budgets.MaximumWitnessSteps - witnessSteps;
            var observed = CheckCardinalAccess(view, actorUid, root, terminals, remaining.MaximumFixturePairs,
                remaining.MaximumScannedEntities, remaining.MaximumExpandedCells, remaining.MaximumFloorProbes,
                maximumReferenceReadbackWork: 0, capturePaths: true,
                maximumWitnessSteps: maximumWitnessSteps, inspectedScene: scene);
            observed = InspectDoorPreconditions(view, actorUid, root, terminals, scene, observed, remaining,
                maximumWitnessSteps, DeclaredRoomDoors([room]));
            work.FixturePairs += observed.FixturePairs; work.ExpandedCells += observed.ExpandedCells;
            work.FloorProbes += observed.FloorProbes; witnessSteps += observed.WitnessSteps;
            if (observed.Status != KsProcgenRoomFixtureStatus.Observed)
                return Fail(observed.Reason, status: observed.Status, doorDetails: observed);
            observed = LabelSourcePaths(observed, room.OwnerId, networkId, out var roomPaths);
            if (observed.Status != KsProcgenRoomFixtureStatus.Observed) return Fail(observed.Reason, status: observed.Status);
            if (roomPaths.Count > 1024 - stage.Connectivity.Ports.Count - paths.Count)
                return Fail("SourceLayoutPassageBudget", status: KsProcgenRoomFixtureStatus.BudgetExceeded);
            paths.AddRange(roomPaths); rooms++;
        }
        var routeExpansionLimit = Math.Min(budgets.MaximumRouteExpandedCells,
            stage.SourceWork?.Remaining(KsProcgenSourceWorkKind.RouteExpandedCells) ?? budgets.MaximumRouteExpandedCells);
        var routePassageLimit = Math.Min(budgets.MaximumRoutePassageSteps,
            stage.SourceWork?.Remaining(KsProcgenSourceWorkKind.RoutePassageSteps) ?? budgets.MaximumRoutePassageSteps);
        if (routeExpansionLimit == 0) return Fail("SourceLayoutRouteBudget", status: KsProcgenRoomFixtureStatus.BudgetExceeded);
        KsProcgenResidualResult? routed = null;
        try
        {
            routed = stage.Connectivity.Route(paths, networkId,
                maxExpandedCells: routeExpansionLimit, maxPassageSteps: routePassageLimit);
        }
        finally
        {
            // Pure, synchronous routing cannot reenter the ledger. On an unexpected exception,
            // reserve the full bounded allowance: no unknown failed work is silently reset.
            if (stage.SourceWork is { } ledger)
            {
                var expansionsValid = ledger.ChargeExecuted(KsProcgenSourceWorkKind.RouteExpandedCells, routed?.ExpandedCells ?? routeExpansionLimit);
                var passagesValid = ledger.ChargeExecuted(KsProcgenSourceWorkKind.RoutePassageSteps, routed?.PassageSteps ?? routePassageLimit);
                if (!expansionsValid || !passagesValid)
                    throw new InvalidOperationException("Residual routing reported work beyond its supplied cumulative allowance.");
            }
        }
        if (routed.Status != KsProcgenResidualStatus.PreliminaryReady)
            return Fail(routed.Issue!.Code, status: routed.Status == KsProcgenResidualStatus.BudgetExceeded
                ? KsProcgenRoomFixtureStatus.BudgetExceeded : KsProcgenRoomFixtureStatus.Rejected, routing: routed);
        return new(work.Report("SourceLayoutNativeInteriorsAndResidualGeometry", observed: true) with
        {
            WitnessSteps = witnessSteps,
            CardinalPaths = Array.AsReadOnly(paths.Select(path => path.Cells).ToArray()),
        }) { ObservedRooms = rooms, RoomPassages = Array.AsReadOnly(paths.ToArray()), Routing = routed };
    }
}
