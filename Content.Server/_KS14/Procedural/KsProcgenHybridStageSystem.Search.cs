using System.Threading;
using System.Linq;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal enum KsProcgenHybridAttemptPhase : byte { Generation, Initialization, Connectivity, Accepted, Aborted }

/// <summary>Detached attempt evidence, never reusable scene geometry or permission to publish.</summary>
internal sealed record KsProcgenHybridSearchAttempt(int Ordinal, KsProcgenHybridAttemptPhase Phase,
    string? IssueCode, bool RetirementVerified, bool CoverRejected)
{
    internal int CoverOrdinal { get; init; } = -1;
    internal IReadOnlyList<int> ResidualOrdinals { get; init; } = [];
}

internal sealed record KsProcgenHybridSearchResult(KsProcgenSourceSearchStatus Status, int Attempts,
    KsProcgenHybridStage? Stage, KsProcgenRoomFixtureReport? Connectivity,
    KsProcgenSourceWorkLedger? Work, KsProcgenPackingSearchSession? Session, KsProcgenIssue? Issue)
{
    internal IReadOnlyList<KsProcgenHybridSearchAttempt> AttemptReports { get; init; } = [];
}

public sealed partial class KsProcgenHybridStageSystem
{
    [Dependency] private KsProcgenRoomFixtureSystem _fixtures = default!;

    /// <summary>Initialize complete scenes with bounded native retries; does not observe an actor's accessibility.</summary>
    internal KsProcgenHybridSearchResult SearchInitialization(KsProcgenProject project, string areaId,
        KsProcgenRoomMapManifest source, KsProcgenRoomEntityExtraction extraction,
        int maximumAttempts = 16, int maximumAllocations = 4096,
        KsProcgenLayoutInstantiationBudgets? sourceBudgets = null, KsProcgenOwnedPlanBudgets? planningBudgets = null,
        KsProcgenOwnedStageBudgets? generatedBudgets = null, CancellationToken cancellationToken = default) =>
        Search(project, areaId, source, extraction, null, maximumAttempts, maximumAllocations,
            sourceBudgets, planningBudgets, generatedBudgets, null, cancellationToken);

    /// <summary>Retry complete combined scenes; never retain a successful source half after residual failure.</summary>
    internal KsProcgenHybridSearchResult SearchGeometry(KsProcgenProject project, string areaId,
        KsProcgenRoomMapManifest source, KsProcgenRoomEntityExtraction extraction, EntityUid actorUid,
        int maximumAttempts = 16, int maximumAllocations = 4096,
        KsProcgenLayoutInstantiationBudgets? sourceBudgets = null, KsProcgenOwnedPlanBudgets? planningBudgets = null,
        KsProcgenOwnedStageBudgets? generatedBudgets = null, KsProcgenSourceConnectivityBudgets? connectivity = null,
        CancellationToken cancellationToken = default) =>
        Search(project, areaId, source, extraction, actorUid, maximumAttempts, maximumAllocations,
        sourceBudgets, planningBudgets, generatedBudgets, connectivity, cancellationToken);

    private KsProcgenHybridSearchResult Search(KsProcgenProject project, string areaId,
        KsProcgenRoomMapManifest source, KsProcgenRoomEntityExtraction extraction, EntityUid? actorUid,
        int maximumAttempts, int maximumAllocations, KsProcgenLayoutInstantiationBudgets? sourceBudgets,
        KsProcgenOwnedPlanBudgets? planningBudgets, KsProcgenOwnedStageBudgets? generatedBudgets,
        KsProcgenSourceConnectivityBudgets? connectivity, CancellationToken cancellationToken)
    {
        sourceBudgets ??= new(); planningBudgets ??= new(); generatedBudgets ??= new(); connectivity ??= new();
        var attempts = 0; KsProcgenHybridStage? stage = null; KsProcgenSourceWorkLedger? work = null;
        var reports = new List<KsProcgenHybridSearchAttempt>();
        var residualChoices = new KsProcgenHybridResidualChoices(maximumAttempts);
        var reusePendingCover = false;
        void Record(KsProcgenHybridAttemptPhase phase, string? code) => reports.Add(new(attempts, phase, code, false, false)
            { CoverOrdinal = residualChoices.CoverOrdinal, ResidualOrdinals = residualChoices.Snapshot });
        KsProcgenPackingSearchSession? session = null;
        KsProcgenHybridSearchResult Result(KsProcgenSourceSearchStatus status, KsProcgenIssue? issue = null,
            KsProcgenRoomFixtureReport? report = null) => new(status, attempts, null, report, work, session, issue)
                { AttemptReports = Array.AsReadOnly(reports.ToArray()) };
        if (_operations.Active || maximumAttempts is < 1 or > 64 || maximumAllocations is < 2 or > 16_384 || actorUid.HasValue && !Exists(actorUid.Value) ||
            sourceBudgets.Packing == null || planningBudgets.AlternativeMaximumRoomCells == null ||
            planningBudgets.AlternativeMaximumRoomCells.Count > 63)
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        sourceBudgets = sourceBudgets with { Packing = sourceBudgets.Packing.Copy() };
        planningBudgets = planningBudgets with
        {
            AlternativeMaximumRoomCells = Array.AsReadOnly(planningBudgets.AlternativeMaximumRoomCells.ToArray()),
        };
        if (!KsProcgenSourceWorkLedger.TryCreate(sourceBudgets, maximumAllocations, out work, connectivity: connectivity))
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        var generatedWork = new KsProcgenHybridPlanningWork(planningBudgets, generatedBudgets);
        KsProcgenHybridSearchResult Execute()
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_layouts.TryCreatePackingSession(project, areaId, source, extraction, sourceBudgets, work!,
                        out session, out var issue, cancellationToken: cancellationToken))
                    return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                while (attempts < maximumAttempts)
                {
                    cancellationToken.ThrowIfCancellationRequested(); attempts++;
                    if (!TryGenerate(project, areaId, source, extraction, out stage, out issue,
                            maximumAllocations: Math.Min(256, maximumAllocations), sourceBudgets: sourceBudgets,
                            planningBudgets: planningBudgets, generatedBudgets: generatedBudgets,
                            cancellationToken: cancellationToken, packingSession: session, sourceWork: work, generatedWork: generatedWork,
                            residualChoices: residualChoices, reusePendingCover: reusePendingCover))
                    {
                        Record(KsProcgenHybridAttemptPhase.Generation, issue?.Code ?? "HybridGenerationFailed");
                        // This exact miss is produced by residual preparation before allocation.
                        // Try other complete tuples; only then reject this pending source cover.
                        if (stage == null && issue?.Code == "OwnedCandidateAlternativeUnavailable" && session!.PendingSelection is { } pending)
                        {
                            if (residualChoices.Advance(expand: false, out var choiceIssue))
                            { reusePendingCover = true; continue; }
                            if (choiceIssue != null) return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: choiceIssue);
                            if (!_definitions.Matches(extraction.Definitions, out issue, cancellationToken: cancellationToken) ||
                                !session.Reject(pending, out issue)) return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                            reports[^1] = reports[^1] with { CoverRejected = true };
                            reusePendingCover = false; continue;
                        }
                        return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                    }
                    var initialized = TryInitialize(stage!, cancellationToken: cancellationToken);
                    if (initialized.Status != KsProcgenStageInitializationStatus.Initialized)
                    {
                        var failure = new KsProcgenIssue(initialized.IssueCode ?? "HybridStageInitializationFailed", "Combined scene initialization failed.");
                        Record(KsProcgenHybridAttemptPhase.Initialization, failure.Code);
                        if (cancellationToken.IsCancellationRequested || initialized.Status != KsProcgenStageInitializationStatus.Rejected ||
                            !RetryableHybridInitialization(failure.Code) || work!.AllocationOverrun)
                            return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                                KsProcgenSourceSearchStatus.InitializationFailed, issue: failure);
                        var rejectedCover = stage!.PackingDecision;
                        if (!Discard(stage, out issue)) return Result(KsProcgenSourceSearchStatus.CleanupFailed, issue: issue);
                        stage = null;
                        reports[^1] = reports[^1] with { RetirementVerified = true };
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!_definitions.Matches(extraction.Definitions, out issue, cancellationToken: cancellationToken))
                            return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                        if (residualChoices.Advance(expand: true, out var choiceIssue))
                        { reusePendingCover = true; continue; }
                        if (choiceIssue != null) return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: choiceIssue);
                        if (!session!.Reject(rejectedCover, out issue)) return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                        reports[^1] = reports[^1] with { CoverRejected = true };
                        reusePendingCover = false;
                        continue;
                    }
                    if (actorUid == null)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!session!.Accept(stage!.PackingDecision)) return Result(KsProcgenSourceSearchStatus.EngineFailure);
                        Record(KsProcgenHybridAttemptPhase.Accepted, null);
                        var retained = stage; stage = null;
                        return new(KsProcgenSourceSearchStatus.Initialized, attempts, retained, null, work, session, null)
                            { AttemptReports = Array.AsReadOnly(reports.ToArray()) };
                    }
                    var observed = _fixtures.InspectHybridConnectivity(stage!, actorUid.Value, budgets: connectivity);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (observed.Status == KsProcgenRoomFixtureStatus.Observed)
                    {
                        if (!session!.Accept(stage!.PackingDecision)) return Result(KsProcgenSourceSearchStatus.EngineFailure);
                        Record(KsProcgenHybridAttemptPhase.Accepted, null);
                        var retained = stage; stage = null;
                        return new(KsProcgenSourceSearchStatus.GeometryObserved, attempts, retained, observed, work, session, null)
                            { AttemptReports = Array.AsReadOnly(reports.ToArray()) };
                    }
                    Record(KsProcgenHybridAttemptPhase.Connectivity, observed.Reason);
                    if (observed.Status != KsProcgenRoomFixtureStatus.Rejected)
                        return Result(observed.Status == KsProcgenRoomFixtureStatus.UnsupportedContent
                            ? KsProcgenSourceSearchStatus.Unsupported : KsProcgenSourceSearchStatus.ObservationFailed, report: observed);
                    var rejected = stage!.PackingDecision;
                    if (!Discard(stage, out issue)) return Result(KsProcgenSourceSearchStatus.CleanupFailed, issue: issue);
                    stage = null;
                    reports[^1] = reports[^1] with { RetirementVerified = true };
                    cancellationToken.ThrowIfCancellationRequested();
                    if (residualChoices.Advance(expand: true, out var remainingIssue))
                    { reusePendingCover = true; continue; }
                    if (remainingIssue != null) return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: remainingIssue);
                    if (!session!.Reject(rejected, out issue)) return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                    reports[^1] = reports[^1] with { CoverRejected = true };
                    reusePendingCover = false;
                }
                return Result(KsProcgenSourceSearchStatus.AttemptLimit);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (reports.Count < attempts) Record(KsProcgenHybridAttemptPhase.Aborted, "HybridStageCancelled");
                return Result(KsProcgenSourceSearchStatus.Cancelled);
            }
            catch (Exception exception)
            {
                Log.Debug($"Combined hybrid search failed: {exception}");
                if (reports.Count < attempts) Record(KsProcgenHybridAttemptPhase.Aborted, "HybridSearchEngineFailure");
                return Result(KsProcgenSourceSearchStatus.EngineFailure);
            }
        }
        return FinishSearchCleanup(Execute(), stage);
    }

    // Only candidate-dependent gas topology/state conflicts can advance this cover search.
    // Drift, unsupported operation, unknown exceptions and resource exhaustion never enter here.
    private static bool RetryableHybridInitialization(string code) => code is
        "OwnedGasDomainLeaks" or "OwnedGasDomainSplit" or "ConflictingBoundGasAssignments" or
        "ConflictingGasDomainStates" or "GasDomainWritePermissionRequired" or "GasRequestHasNoVolume";

    /// <summary>Return unverified cleanup ownership, including already-inactive handles.</summary>
    internal KsProcgenHybridSearchResult FinishSearchCleanup(KsProcgenHybridSearchResult result, KsProcgenHybridStage? stage)
    {
        if (stage == null) return result;
        try
        {
            if (!Discard(stage, out var cleanupIssue))
                return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage, Issue = cleanupIssue };
        }
        catch (Exception exception)
        {
            Log.Debug($"Combined hybrid cleanup failed: {exception}");
            return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage,
                Issue = new("HybridStageCleanupFailure", "Cleanup threw before captured retirement could be verified.") };
        }
        var reports = result.AttemptReports.ToArray();
        if (reports.Length > 0 && reports[^1].Ordinal == result.Attempts && reports[^1].Phase != KsProcgenHybridAttemptPhase.Accepted)
            reports[^1] = reports[^1] with { RetirementVerified = true };
        return result with { Stage = null, AttemptReports = Array.AsReadOnly(reports) };
    }
}
