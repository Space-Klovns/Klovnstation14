using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// One frozen geometric search with explicit accept/reject decisions and cumulative work limits.
/// Rejection applies to a complete selected cover, not an option at every location/orientation.
/// Native materialization, actor/door validation and cleanup remain the caller's responsibilities.
/// </summary>
public sealed class KsProcgenPackingSearchSession
{
    private readonly KsProcgenRequestSnapshot _request;
    private readonly IReadOnlyList<KsProcgenLayoutFamily> _families;
    private readonly KsProcgenPackingBudgets _limits;
    private readonly KsProcgenPackingEligibility? _eligibility;
    private readonly bool _draftTransit;
    private readonly HashSet<Vector2i> _existingPassages;
    private readonly KsProcgenPackingRejections _rejected = new();
    private KsProcgenPackingResult? _pending;
    private KsProcgenPackingRejections.Placement[]? _identity;
    private bool _stopped;

    private KsProcgenPackingSearchSession(KsProcgenRequestSnapshot request, IReadOnlyList<KsProcgenLayoutFamily> families,
        KsProcgenPackingBudgets limits, KsProcgenPackingEligibility? eligibility, bool draftTransit, HashSet<Vector2i> existingPassages)
    { _request = request; _families = families; _limits = limits; _eligibility = eligibility; _draftTransit = draftTransit; _existingPassages = existingPassages; }

    public int SearchNodes { get; private set; }
    public int CandidateProbes { get; private set; }
    public int RouteExpandedCells { get; private set; }
    public int RoomTransitWork { get; private set; }
    public int RejectionWork { get; private set; }
    public int GeometryWork { get; private set; }
    public int RejectedCovers => _rejected.Count;
    /// <summary>Decision identity and diagnostics only; never native clearance or write authority.</summary>
    public KsProcgenPackingResult? PendingSelection => _pending;

    public static bool TryCreate(KsProcgenRequest request, IReadOnlyList<KsProcgenLayoutFamily> families,
        out KsProcgenPackingSearchSession? session, out KsProcgenIssue? issue,
        KsProcgenPackingBudgets? budgets = null, KsProcgenPackingEligibility? eligibility = null,
        bool allowDraftRoomTransit = false, IReadOnlySet<Vector2i>? inspectedExistingPassages = null,
        CancellationToken cancellationToken = default) =>
        TryCreate(request, families, out session, out issue, out _, budgets: budgets, eligibility: eligibility,
            allowDraftRoomTransit: allowDraftRoomTransit, inspectedExistingPassages: inspectedExistingPassages, cancellationToken: cancellationToken);

    public static bool TryCreate(KsProcgenRequest request, IReadOnlyList<KsProcgenLayoutFamily> families,
        out KsProcgenPackingSearchSession? session, out KsProcgenIssue? issue, out int geometryWorkUsed,
        KsProcgenPackingBudgets? budgets = null, KsProcgenPackingEligibility? eligibility = null,
        bool allowDraftRoomTransit = false, IReadOnlySet<Vector2i>? inspectedExistingPassages = null,
        CancellationToken cancellationToken = default)
    {
        session = null; issue = null; geometryWorkUsed = 0;
        if (cancellationToken.IsCancellationRequested)
        { issue = new("PackingSessionCancelled", "Packing session capture was cancelled."); return false; }
        var limits = (budgets ?? new()).Copy();
        if (!KsProcgenPackingPlanner.ValidBudgets(limits))
        { issue = new("InvalidPackingBudgets", "Search-session work allowances or geometry-work version are invalid."); return false; }
        var geometry = new KsProcgenPackingGeometryWork(limits.MaxGeometryWork, cancellationToken);
        try
        {
            return TryCreateCore(request, families, limits, geometry, eligibility, allowDraftRoomTransit, inspectedExistingPassages,
                out session, out issue, cancellationToken);
        }
        finally { geometryWorkUsed = geometry.Used; }
    }

    private static bool TryCreateCore(KsProcgenRequest request, IReadOnlyList<KsProcgenLayoutFamily> families,
        KsProcgenPackingBudgets limits, KsProcgenPackingGeometryWork geometry, KsProcgenPackingEligibility? eligibility,
        bool allowDraftRoomTransit, IReadOnlySet<Vector2i>? inspectedExistingPassages,
        out KsProcgenPackingSearchSession? session, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        session = null; issue = null;
        if (cancellationToken.IsCancellationRequested)
        { issue = new("PackingSessionCancelled", "Packing session capture was cancelled."); return false; }
        if (families == null || families.Count > 4096 || families.Any(family => family == null || !family.TryValidateBounded(out _, geometry)) ||
            families.Select(family => family.Id).Distinct(StringComparer.Ordinal).Count() != families.Count)
        { issue = new(cancellationToken.IsCancellationRequested ? "PackingSessionCancelled" : geometry.Exhausted ? "PackingGeometryWorkBudget" : "InvalidPackingSessionLibrary",
            "A search session requires a bounded immutable room library."); return false; }
        if (!KsProcgenRequestSnapshot.TryCapture(request, out var snapshot, out issue)) return false;
        if (eligibility != null && !eligibility.Matches(families))
        { issue = new("UnknownPackingOrientation", "Eligibility must match the frozen room library."); return false; }
        var existing = inspectedExistingPassages?.ToHashSet() ?? new HashSet<Vector2i>();
        if (!KsProcgenGeometry.TryNormalize(snapshot!.CopyRequest(), out var shape, out issue)) return false;
        if (existing.Any(cell => !shape!.ContainsTarget(cell)))
        { issue = new("InvalidRouteContext", "Inspected passages must lie inside the frozen target."); return false; }
        var captured = new KsProcgenPackingSearchSession(snapshot, KsProcgenReadOnly.Copy(families), limits, eligibility, allowDraftRoomTransit, existing)
        { GeometryWork = geometry.Used };
        if (cancellationToken.IsCancellationRequested)
        { issue = new("PackingSessionCancelled", "Packing session capture was cancelled."); return false; }
        session = captured; return true;
    }

    /// <summary>Checks the frozen request, identical immutable library objects and effective eligibility.</summary>
    public bool Matches(KsProcgenRequest request, IReadOnlyList<KsProcgenLayoutFamily> families,
        KsProcgenPackingEligibility? eligibility, bool allowDraftRoomTransit,
        IReadOnlySet<Vector2i>? inspectedExistingPassages = null)
    {
        if (_draftTransit != allowDraftRoomTransit || !_existingPassages.SetEquals(inspectedExistingPassages ?? new HashSet<Vector2i>()) ||
            families.Count != _families.Count ||
            families.Where((family, index) => !ReferenceEquals(family, _families[index])).Any() ||
            !KsProcgenRequestSnapshot.TryCapture(request, out var snapshot, out _) || snapshot!.DeclarationHash != _request.DeclarationHash)
            return false;
        if (_eligibility != null) return eligibility != null && _eligibility.Orientations.SequenceEqual(eligibility.Orientations);
        return eligibility == null || eligibility.Matches(families) && eligibility.Orientations.Count ==
            families.Sum(family => family.Options.Count * family.AllowedQuarterTurns.Count);
    }

    public KsProcgenPackingResult Next(CancellationToken cancellationToken = default, int? maximumGeometryWork = null)
    {
        if (cancellationToken.IsCancellationRequested)
        { _pending = null; _identity = null; _stopped = true; return KsProcgenPackingPlanner.CancelledResult(0, 0, 0, 0, 0, 0); }
        if (_pending != null) return Failure(KsProcgenPackingStatus.InvalidInput, "PackingDecisionRequired");
        if (_stopped) return Failure(KsProcgenPackingStatus.InvalidInput, "PackingSessionStopped");
        if (maximumGeometryWork is < 0 or > 64_000_000) return Failure(KsProcgenPackingStatus.InvalidInput, "InvalidPackingGeometryBudget");
        var remaining = new KsProcgenPackingBudgets { MaxSearchNodes = _limits.MaxSearchNodes - SearchNodes,
            GeometryWorkVersion = _limits.GeometryWorkVersion,
            MaxGeometryWork = Math.Min(_limits.MaxGeometryWork - GeometryWork, maximumGeometryWork ?? _limits.MaxGeometryWork),
            MaxCandidateProbes = _limits.MaxCandidateProbes - CandidateProbes, MaxSearchDepth = _limits.MaxSearchDepth,
            MaxRouteExpandedCells = _limits.MaxRouteExpandedCells - RouteExpandedCells,
            MaxRoomTransitWork = _limits.MaxRoomTransitWork - RoomTransitWork,
            MaxRejectionWork = _limits.MaxRejectionWork - RejectionWork,
            PreferredPrefabCoveragePercent = _limits.PreferredPrefabCoveragePercent };
        if (remaining.MaxSearchNodes <= 0 || remaining.MaxCandidateProbes <= 0 || remaining.MaxRouteExpandedCells <= 0)
        { _stopped = true; return Failure(KsProcgenPackingStatus.BudgetExceeded, "PackingSessionBudgetExceeded"); }
        KsProcgenPackingResult result;
        try
        {
            result = KsProcgenPackingPlanner.PlanCore(_request.CopyRequest(), _families, remaining, _existingPassages,
                _eligibility, _draftTransit, _rejected, cancellationToken: cancellationToken, validatedLibrary: true);
        }
        catch
        {
            // Unknown failed work cannot be refunded and retried against a fresh allowance.
            SearchNodes += remaining.MaxSearchNodes; CandidateProbes += remaining.MaxCandidateProbes;
            RouteExpandedCells += remaining.MaxRouteExpandedCells; RoomTransitWork += remaining.MaxRoomTransitWork;
            RejectionWork += remaining.MaxRejectionWork; GeometryWork += remaining.MaxGeometryWork;
            _pending = null; _identity = null; _stopped = true; throw;
        }
        SearchNodes += result.SearchNodes; CandidateProbes += result.CandidateProbes;
        RouteExpandedCells += result.RouteExpandedCells; RoomTransitWork += result.RoomTransitWork; RejectionWork += result.RejectionWork;
        GeometryWork += result.GeometryWork;
        if (result.Status != KsProcgenPackingStatus.GeometryReady) { _stopped = true; return result; }
        if (!KsProcgenPackingRejections.TryFreeze(result.Placements, out var identity))
        { _stopped = true; return Failure(KsProcgenPackingStatus.InvalidInput, "InvalidPackingSelectionIdentity"); }
        if (cancellationToken.IsCancellationRequested)
        {
            _stopped = true;
            return KsProcgenPackingPlanner.CancelledResult(result.SearchNodes, result.CandidateProbes,
                result.RouteExpandedCells, result.RoomTransitWork, result.RejectionWork, result.GeometryWork);
        }
        _pending = result; _identity = identity; return result;
    }

    public bool Reject(KsProcgenPackingResult selection, out KsProcgenIssue? issue)
    {
        issue = null;
        if (_pending == null || !ReferenceEquals(_pending, selection))
        { issue = new("UnknownPackingDecision", "Only this session's pending selection can be rejected."); return false; }
        var added = _rejected.TryAdd(_identity!, _limits.MaxRejectionWork - RejectionWork, out var consumed);
        RejectionWork += consumed; _pending = null; _identity = null;
        if (added) return true;
        _stopped = true; issue = new("PackingRejectionBudgetExceeded", "Complete-cover rejection exhausted its shared work or cover allowance."); return false;
    }

    public bool Accept(KsProcgenPackingResult selection)
    {
        if (_pending == null || !ReferenceEquals(_pending, selection)) return false;
        _pending = null; _identity = null; _stopped = true; return true;
    }

    private static KsProcgenPackingResult Failure(KsProcgenPackingStatus status, string code) =>
        new() { Status = status, Issue = new(code, "The frozen packing session cannot advance without an eligible decision and remaining work.") };
}
