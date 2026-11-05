using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// Bounds only the geometry search. Route and engine validators have separate mandatory budgets.
/// </summary>
[DataDefinition]
public sealed partial class KsProcgenPackingBudgets
{
    [DataField] public int MaxSearchNodes = 50_000;
    [DataField] public int MaxCandidateProbes = 2_000_000;
    [DataField] public int MaxSearchDepth = 512;
    [DataField] public int MaxRouteExpandedCells = 1_000_000;
    [DataField] public int MaxRoomTransitWork = 1_000_000;
    [DataField] public int MaxRejectionWork = 1_000_000;
    [DataField] public int PreferredPrefabCoveragePercent = 70;

    public KsProcgenPackingBudgets Copy() => new()
    {
        MaxSearchNodes = MaxSearchNodes, MaxCandidateProbes = MaxCandidateProbes,
        MaxSearchDepth = MaxSearchDepth, MaxRouteExpandedCells = MaxRouteExpandedCells,
        MaxRoomTransitWork = MaxRoomTransitWork, MaxRejectionWork = MaxRejectionWork,
        PreferredPrefabCoveragePercent = PreferredPrefabCoveragePercent,
    };
}

public enum KsProcgenPackingStatus : byte
{
    GeometryReady,
    InvalidInput,
    NoGeometricCover,
    NoPreliminaryRoute,
    BudgetExceeded,
    NoEligibleCover,
}

/// <summary>
/// Complete cell ownership only. This never implies that ports, hull, or spawned entities validate.
/// </summary>
public sealed class KsProcgenPackingResult
{
    public KsProcgenPackingStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public bool SearchComplete { get; init; }
    public int SearchNodes { get; init; }
    public int CandidateProbes { get; init; }
    public int RouteExpandedCells { get; init; }
    public int RoomTransitWork { get; init; }
    public int RejectionWork { get; init; }
    /// <summary>Speculative room paths need native replacement before composed-map acceptance.</summary>
    public bool RequiresRoomTransitValidation { get; init; }
    public int MatchedExteriorEdges { get; init; }
    public int PrefabCells { get; init; }
    public IReadOnlyList<KsProcgenPlacementCandidate> Placements { get; init; } = [];
    public IReadOnlyList<(Vector2i Cell, KsProcgenCellClaim Claim)> CellClaims { get; init; } = [];
    public KsProcgenResidualResult? ResidualRouting { get; init; }
}

/// <summary>
/// Search over exact cell reservations, room choice, rotations, and procedural residuals.
/// This stage produces geometry for later connectivity, hull, and engine checks.
/// </summary>
public static partial class KsProcgenPackingPlanner
{
    public static KsProcgenPackingResult Plan(
        KsProcgenRequest request,
        IReadOnlyList<KsProcgenLayoutFamily> families,
        KsProcgenPackingBudgets? budgets = null,
        IReadOnlySet<Vector2i>? inspectedExistingPassages = null,
        KsProcgenPackingEligibility? eligibility = null,
        bool allowDraftRoomTransit = false) =>
        PlanCore(request, families, budgets, inspectedExistingPassages, eligibility, allowDraftRoomTransit, null);

    internal static bool ValidBudgets(KsProcgenPackingBudgets budgets) =>
        budgets.MaxSearchNodes is > 0 and <= 50_000 && budgets.MaxCandidateProbes is > 0 and <= 2_000_000 &&
        budgets.MaxSearchDepth is > 0 and <= 512 && budgets.MaxRouteExpandedCells is > 0 and <= 1_000_000 &&
        budgets.MaxRoomTransitWork is >= 0 and <= 1_000_000 && budgets.MaxRejectionWork is >= 0 and <= 1_000_000 &&
        budgets.PreferredPrefabCoveragePercent is >= 0 and <= 100;

    internal static KsProcgenPackingResult PlanCore(KsProcgenRequest request, IReadOnlyList<KsProcgenLayoutFamily> families,
        KsProcgenPackingBudgets? budgets, IReadOnlySet<Vector2i>? inspectedExistingPassages,
        KsProcgenPackingEligibility? eligibility, bool allowDraftRoomTransit, KsProcgenPackingRejections? rejections)
    {
        budgets ??= new KsProcgenPackingBudgets();
        inspectedExistingPassages ??= new HashSet<Vector2i>();
        if (families == null || !ValidBudgets(budgets))
        {
            return new KsProcgenPackingResult
            {
                Status = KsProcgenPackingStatus.InvalidInput,
                Issue = new KsProcgenIssue("InvalidPackingBudgets", "Packing budgets or coverage target are invalid."),
            };
        }

        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out var issue))
            return new KsProcgenPackingResult { Status = KsProcgenPackingStatus.InvalidInput, Issue = issue };

        if (shape!.EntranceContract != null || request.ConnectivityPolicy == KsProcgenConnectivityPolicy.DeclaredNetworks)
            return new()
            {
                Status = KsProcgenPackingStatus.InvalidInput,
                Issue = new("UnsupportedEntranceAwarePacking", "Group-aware carving/partitioning must replace legacy routing before generation."),
            };

        if (allowDraftRoomTransit && (shape.ConstantRegions.Count != 0 || shape.PreservedCells.Count != 0))
            return new() { Status = KsProcgenPackingStatus.InvalidInput,
                Issue = new("UnsupportedConstantDraftTransit", "Constant room transit needs inspected paths, not speculative footprint permission.") };

        if (request.RootCells.Any(root => !shape!.ContainsTarget(root)) ||
            inspectedExistingPassages.Any(cell => !shape!.ContainsTarget(cell)))
        {
            return new KsProcgenPackingResult
            {
                Status = KsProcgenPackingStatus.InvalidInput,
                Issue = new KsProcgenIssue("InvalidRouteContext", "Roots and inspected passages must lie in the target."),
            };
        }

        var familyIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var family in families)
        {
            if (family == null || !family.TryValidate(out issue) || !familyIds.Add(family.Id))
            {
                return new KsProcgenPackingResult
                {
                    Status = KsProcgenPackingStatus.InvalidInput,
                    Issue = issue ?? new KsProcgenIssue("DuplicateFamily", "Room family IDs must be unique."),
                };
            }
        }

        if (eligibility != null && !eligibility.Matches(families))
            return new()
            {
                Status = KsProcgenPackingStatus.InvalidInput,
                Issue = new("UnknownPackingOrientation", "Eligibility must refer only to supplied alternatives and permitted family rotations."),
            };

        if (shape!.TargetCells.Count == 0)
        {
            if (rejections != null)
            {
                if (!rejections.TryContains([], budgets.MaxRejectionWork, out var rejected, out var used))
                    return new() { Status = KsProcgenPackingStatus.BudgetExceeded, RejectionWork = used,
                        Issue = new("PackingRejectionBudgetExceeded", "Complete-cover lookup exhausted its work allowance.") };
                if (rejected) return new() { Status = KsProcgenPackingStatus.NoEligibleCover, SearchComplete = true, RejectionWork = used,
                    Issue = new("AllCompleteCoversRejected", "The empty target's complete cover was already rejected.") };
            }
            return new KsProcgenPackingResult
            {
                Status = KsProcgenPackingStatus.GeometryReady,
                SearchComplete = true,
            };
        }

        if (request.Mode == KsProcgenMode.Prefabs && families.Count == 0 &&
            shape.TargetCells.Count != shape.PreservedCells.Count)
        {
            return new KsProcgenPackingResult
            {
                Status = KsProcgenPackingStatus.NoGeometricCover,
                SearchComplete = true,
                Issue = new KsProcgenIssue("NoRoomLibrary", "Prefab mode needs eligible room layouts for uncovered cells."),
            };
        }

        var plan = new KsProcgenPlan(shape);
        var selected = new List<KsProcgenPlacementCandidate>();
        var scores = new Dictionary<Vector2i, int>();
        foreach (var cell in shape.TargetCells)
        {
            var score = 0;
            if (!shape.ContainsTarget(cell + new Vector2i(1, 0))) score++;
            if (!shape.ContainsTarget(cell + new Vector2i(-1, 0))) score++;
            if (!shape.ContainsTarget(cell + new Vector2i(0, 1))) score++;
            if (!shape.ContainsTarget(cell + new Vector2i(0, -1))) score++;
            scores.Add(cell, score);
        }

        var orderedCells = new SortedSet<Vector2i>(Comparer<Vector2i>.Create((left, right) =>
        {
            var compare = scores[right].CompareTo(scores[left]);
            if (compare != 0) return compare;
            compare = left.Y.CompareTo(right.Y);
            return compare != 0 ? compare : left.X.CompareTo(right.X);
        }));
        foreach (var cell in shape.TargetCells)
        {
            if (!shape.ContainsPreserved(cell))
                orderedCells.Add(cell);
        }

        var sortedFamilies = families.OrderBy(family => family.Id, StringComparer.Ordinal).ToArray();
        var desiredPrefabCells = (int) Math.Floor(
            (shape.TargetCells.Count - shape.PreservedCells.Count) *
            budgets.PreferredPrefabCoveragePercent / 100.0 + 0.5);

        var searchComplete = true;
        var searchNodes = 0;
        var candidateProbes = 0;
        var routeExpandedCells = 0;
        var roomTransitWork = 0;
        var rejectionWork = 0;
        var sawUnrejectedCover = false;
        var rejectionExhausted = false;
        var sawGeometricCover = false;
        KsProcgenIssue? lastRouteIssue = null;
        var bestExterior = -1;
        var bestCoverageDistance = int.MaxValue;
        var bestPrefabCells = -1;
        IReadOnlyList<KsProcgenPlacementCandidate> bestPlacements = [];
        IReadOnlyList<(Vector2i Cell, KsProcgenCellClaim Claim)> bestClaims = [];
        KsProcgenResidualResult? bestRouting = null;

        void Evaluate(int matchedExterior, int prefabCells)
        {
            if (orderedCells.Count != 0)
                return;

            sawGeometricCover = true;
            // A complete cover that cannot improve the retained result needs no route search.
            var coverageDistance = Math.Abs(prefabCells - desiredPrefabCells);
            if (matchedExterior < bestExterior ||
                (matchedExterior == bestExterior && coverageDistance > bestCoverageDistance) ||
                (matchedExterior == bestExterior && coverageDistance == bestCoverageDistance &&
                 prefabCells <= bestPrefabCells))
                return;

            if (rejections != null)
            {
                var queried = rejections.TryContains(selected, budgets.MaxRejectionWork - rejectionWork,
                    out var rejected, out var used);
                rejectionWork += used;
                if (!queried)
                { searchComplete = false; rejectionExhausted = true; lastRouteIssue = new("PackingRejectionBudgetExceeded", "Complete-cover lookup exhausted its shared work allowance."); return; }
                if (rejected) return;
            }
            sawUnrejectedCover = true;
            var remainingRouteBudget = budgets.MaxRouteExpandedCells - routeExpandedCells;
            if (remainingRouteBudget <= 0)
            {
                searchComplete = false;
                return;
            }

            var completeClaims = plan.SnapshotTargetClaims();
            var proposed = new KsProcgenPackingResult { Status = KsProcgenPackingStatus.GeometryReady,
                Placements = selected.ToArray(), CellClaims = completeClaims };
            KsProcgenResidualResult preliminary;
            if (allowDraftRoomTransit && selected.Any(placement => placement.Ports.Count != 0))
            {
                var drafted = TryDraftRoomPassages(proposed, request.RootCells, budgets.MaxRoomTransitWork - roomTransitWork,
                    out var paths, out var consumed, out var draftIssue);
                roomTransitWork += consumed;
                if (!drafted)
                {
                    lastRouteIssue = draftIssue;
                    if (draftIssue?.Code == "DraftRoomTransitBudget") searchComplete = false;
                    return;
                }
                preliminary = KsProcgenResidualConnector.ConnectThroughRooms(shape, proposed,
                    request.RootCells, inspectedExistingPassages, paths, DraftNetworkId,
                    maxExpandedCells: Math.Min(remainingRouteBudget, 1_000_000), maxPassageSteps: 262_144);
            }
            else
                preliminary = KsProcgenResidualConnector.Connect(shape, proposed,
                    request.RootCells, inspectedExistingPassages,
                    maxExpandedCells: Math.Min(remainingRouteBudget, 1_000_000),
                    requireAllProceduralConnected: request.Mode == KsProcgenMode.Procedural &&
                        request.ConnectivityPolicy == KsProcgenConnectivityPolicy.SingleNetwork);
            routeExpandedCells += preliminary.ExpandedCells;
            if (preliminary.Status != KsProcgenResidualStatus.PreliminaryReady)
            {
                lastRouteIssue = preliminary.Issue;
                if (preliminary.Status == KsProcgenResidualStatus.BudgetExceeded)
                    searchComplete = false;
                return;
            }

            bestExterior = matchedExterior;
            bestCoverageDistance = coverageDistance;
            bestPrefabCells = prefabCells;
            bestPlacements = selected.ToArray();
            bestClaims = completeClaims;
            bestRouting = preliminary;
        }

        void Search(int depth, int matchedExterior, int prefabCells)
        {
            if (rejectionExhausted) return;
            if (searchNodes >= budgets.MaxSearchNodes)
            {
                searchComplete = false;
                return;
            }

            searchNodes++;
            if (orderedCells.Count == 0)
            {
                Evaluate(matchedExterior, prefabCells);
                return;
            }

            if (depth >= budgets.MaxSearchDepth)
            {
                searchComplete = false;
                if (request.Mode != KsProcgenMode.Prefabs)
                    FillRemainderAndEvaluate(matchedExterior, prefabCells);
                return;
            }

            if (request.Mode != KsProcgenMode.Procedural)
            {
                var pivot = orderedCells.Min;
                var candidates = new List<KsProcgenPlacementCandidate>();
                foreach (var family in sortedFamilies)
                {
                    var remainingProbes = budgets.MaxCandidateProbes - candidateProbes;
                    if (remainingProbes <= 0)
                    {
                        searchComplete = false;
                        break;
                    }

                    var proposed = KsProcgenLayoutGeometry.FindCandidatesCovering(family, shape, pivot,
                        remainingProbes, out var complete, out var probesUsed);
                    candidateProbes += probesUsed;
                    if (!complete)
                        searchComplete = false;

                    foreach (var candidate in proposed)
                    {
                        if ((eligibility == null || eligibility.Allows(candidate)) &&
                            candidate.Claims.All(entry => orderedCells.Contains(entry.Cell)))
                            candidates.Add(candidate);
                    }
                }

                foreach (var candidate in candidates
                             .OrderByDescending(candidate => candidate.MatchedExteriorEdges)
                             .ThenBy(candidate => SeededRank(request.Seed, candidate)))
                {
                    var checkpoint = plan.Checkpoint();
                    if (!KsProcgenLayoutGeometry.TryClaimCandidate(plan, candidate))
                        continue;

                    foreach (var (cell, _) in candidate.Claims)
                        orderedCells.Remove(cell);

                    selected.Add(candidate);
                    var placedPrefabCells = candidate.Claims.Count(entry =>
                        entry.Claim.Disposition == KsProcgenCellDisposition.Prefab);
                    Search(depth + 1, matchedExterior + candidate.MatchedExteriorEdges,
                        prefabCells + placedPrefabCells);
                    selected.RemoveAt(selected.Count - 1);

                    plan.Rollback(checkpoint);
                    foreach (var (cell, _) in candidate.Claims)
                        orderedCells.Add(cell);

                    if (searchNodes >= budgets.MaxSearchNodes)
                        break;
                }
            }

            if (request.Mode == KsProcgenMode.Prefabs)
                return;

            var residual = orderedCells.Min;
            var residualCheckpoint = plan.Checkpoint();
            if (!plan.TryClaim(residual,
                    new KsProcgenCellClaim("<procedural-residual>", KsProcgenCellDisposition.ProceduralFloor)))
                return;

            orderedCells.Remove(residual);
            Search(depth + 1, matchedExterior, prefabCells);
            plan.Rollback(residualCheckpoint);
            orderedCells.Add(residual);
        }

        void FillRemainderAndEvaluate(int matchedExterior, int prefabCells)
        {
            var checkpoint = plan.Checkpoint();
            var remaining = orderedCells.ToArray();
            foreach (var cell in remaining)
            {
                if (!plan.TryClaim(cell, new KsProcgenCellClaim("<procedural-residual>",
                        KsProcgenCellDisposition.ProceduralFloor)))
                {
                    plan.Rollback(checkpoint);
                    foreach (var restoredCell in remaining)
                        orderedCells.Add(restoredCell);
                    return;
                }

                orderedCells.Remove(cell);
            }

            Evaluate(matchedExterior, prefabCells);
            plan.Rollback(checkpoint);
            foreach (var cell in remaining)
                orderedCells.Add(cell);
        }

        if (request.Mode == KsProcgenMode.Procedural)
            FillRemainderAndEvaluate(0, 0);
        else
        {
            if (request.Mode == KsProcgenMode.Hybrid)
                FillRemainderAndEvaluate(0, 0);

            Search(0, 0, 0);
        }

        if (bestExterior < 0)
        {
            var status = !searchComplete
                ? KsProcgenPackingStatus.BudgetExceeded
                : sawGeometricCover && !sawUnrejectedCover
                    ? KsProcgenPackingStatus.NoEligibleCover
                    : sawGeometricCover
                    ? KsProcgenPackingStatus.NoPreliminaryRoute
                    : KsProcgenPackingStatus.NoGeometricCover;
            return new KsProcgenPackingResult
            {
                Status = status,
                SearchComplete = searchComplete,
                SearchNodes = searchNodes,
                CandidateProbes = candidateProbes,
                RouteExpandedCells = routeExpandedCells,
                RoomTransitWork = roomTransitWork,
                RejectionWork = rejectionWork,
                Issue = status == KsProcgenPackingStatus.NoEligibleCover
                    ? new("AllCompleteCoversRejected", "Every discovered complete cover was rejected by this search session.")
                    : status == KsProcgenPackingStatus.NoPreliminaryRoute
                    ? lastRouteIssue ?? new KsProcgenIssue("NoPreliminaryRoute", "No geometric cover passed preliminary routing.")
                    : new KsProcgenIssue(status == KsProcgenPackingStatus.NoGeometricCover
                            ? "NoGeometricCover" : "SearchBudgetExceeded",
                        status == KsProcgenPackingStatus.NoGeometricCover
                            ? "No exact cell cover was found." : "Search stopped before a complete routed cover was found."),
            };
        }

        return new KsProcgenPackingResult
        {
            Status = KsProcgenPackingStatus.GeometryReady,
            SearchComplete = searchComplete,
            SearchNodes = searchNodes,
            CandidateProbes = candidateProbes,
            RouteExpandedCells = routeExpandedCells,
            RoomTransitWork = roomTransitWork,
            RejectionWork = rejectionWork,
            RequiresRoomTransitValidation = allowDraftRoomTransit && bestPlacements.Any(placement => placement.Ports.Count != 0),
            MatchedExteriorEdges = bestExterior,
            PrefabCells = bestPrefabCells,
            Placements = bestPlacements,
            CellClaims = bestClaims,
            ResidualRouting = bestRouting,
        };
    }

    private static ulong SeededRank(int rootSeed, KsProcgenPlacementCandidate candidate)
    {
        var hash = KsProcgenStableHash.Create();
        hash.AddInt(rootSeed);
        hash.AddString("selection");
        hash.AddString(candidate.FamilyId);
        hash.AddString(candidate.OptionId);
        hash.AddInt(candidate.Origin.X);
        hash.AddInt(candidate.Origin.Y);
        hash.AddInt(candidate.QuarterTurns);
        return hash.Value;
    }
}
