using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenOwnedNativeSearchResult(KsProcgenSourceSearchStatus Status, int Attempts,
    KsProcgenOwnedStage? Stage, KsProcgenIssue? Issue, IReadOnlyList<KsProcgenNativeSearchAttempt> AttemptReports,
    KsProcgenSourceWorkLedger? NativeWork)
{
    internal KsProcgenProvisionalCleanup? PendingCleanup { get; init; }
    internal KsProcgenOwnedStageResult? StageResult { get; init; }
    internal KsProcgenIssue? CleanupIssue { get; init; }
}

internal sealed record KsProcgenOwnedNativeSearchProgress(int Attempts,
    IReadOnlyList<KsProcgenNativeSearchAttempt> AttemptReports, KsProcgenOwnedNativeSearchResult? Result);

public sealed partial class KsProcgenOwnedStageSystem
{
    /// <summary>Synchronous adapter over the same resumable native search used by editor jobs.</summary>
    internal KsProcgenOwnedNativeSearchResult SearchInitialization(KsProcgenProjectArea area,
        KsProcgenPrototypeManifest definitions, int maximumAttempts = 16, int maximumAllocations = 4096,
        KsProcgenOwnedPlanBudgets? planningBudgets = null, KsProcgenOwnedStageBudgets? stageBudgets = null,
        CancellationToken cancellationToken = default)
    {
        foreach (var step in SearchInitializationSteps(area, definitions, maximumAttempts: maximumAttempts,
                     maximumAllocations: maximumAllocations, planningBudgets: planningBudgets,
                     stageBudgets: stageBudgets, cancellationToken: cancellationToken))
            if (step.Result != null) return step.Result;
        throw new InvalidOperationException("Native search must produce one terminal result.");
    }

    /// <summary>Advance at most one complete native attempt per MoveNext, on the server thread.</summary>
    internal IEnumerable<KsProcgenOwnedNativeSearchProgress> SearchInitializationSteps(KsProcgenProjectArea area,
        KsProcgenPrototypeManifest definitions, int maximumAttempts = 16, int maximumAllocations = 4096,
        KsProcgenOwnedPlanBudgets? planningBudgets = null, KsProcgenOwnedStageBudgets? stageBudgets = null,
        CancellationToken cancellationToken = default, bool willObserveAtmosphere = false)
    {
        var attempts = 0;
        var ordinal = 0;
        var reports = new List<KsProcgenNativeSearchAttempt>();
        KsProcgenOwnedStage? stage = null;
        KsProcgenSourceWorkLedger? nativeWork = null;
        KsProcgenOwnedNativeSearchResult Result(KsProcgenSourceSearchStatus status, KsProcgenIssue? issue = null,
            KsProcgenOwnedStage? retained = null, KsProcgenOwnedStageResult? stageResult = null) => new(status, attempts, retained, issue,
                Array.AsReadOnly(reports.ToArray()), nativeWork) { StageResult = stageResult };
        bool Retire(KsProcgenOwnedStage captured, out KsProcgenIssue? issue)
        {
            try { return Discard(captured, out issue); }
            catch (Exception exception)
            {
                Log.Debug($"Pure native search cleanup failed: {exception}");
                issue = new("OwnedSearchCleanupFailure", "Cleanup threw before captured retirement could be verified.");
                return false;
            }
        }
        void Record(KsProcgenNativeAttemptPhase phase, string? code) => reports.Add(new(attempts, phase, code, false, false)
            { ProceduralCandidateOrdinal = ordinal });
        planningBudgets ??= new(); stageBudgets ??= new() { PrototypeCapture = definitions?.Limits ?? new() };
        KsProcgenOwnedNativeSearchResult? Validate()
        {
            if (_operations.Active || area == null || definitions == null || area.Library != null ||
                area.Request.CopyRequest().Mode != KsProcgenMode.Procedural || maximumAttempts is < 1 or > 64 ||
                maximumAllocations is < 2 or > 16_384)
                return Result(KsProcgenSourceSearchStatus.InvalidInput);
            if (PendingCleanupFailure() is { } pendingFailure)
                return Result(KsProcgenSourceSearchStatus.CleanupFailed, issue: pendingFailure.Issue) with
                    { PendingCleanup = pendingFailure.PendingCleanup };
            if (planningBudgets.AlternativeMaximumRoomCells == null || planningBudgets.AlternativeMaximumRoomCells.Count > 63 ||
                stageBudgets.PrototypeCapture == null || stageBudgets.MaximumTerrainCells is < 1 or > 65_536 ||
                stageBudgets.MaximumSpawnedEntities is < 1 or > KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage ||
                stageBudgets.MaximumPlacementWork is < 0 or > 131_072 || stageBudgets.MaximumPrototypeImageCharacters is < 0 or > 67_108_864 ||
                stageBudgets.MaximumElectricalWork is < 0 or > 1_000_000)
                return Result(KsProcgenSourceSearchStatus.InvalidInput);
            if (!KsProcgenSourceWorkLedger.TryCreate(new(), maximumAllocations, out nativeWork))
                return Result(KsProcgenSourceSearchStatus.InvalidInput);
            return null;
        }
        var invalid = Validate();
        if (invalid != null)
        {
            yield return new(attempts, invalid.AttemptReports, invalid);
            yield break;
        }
        var frozenDefinitions = definitions!;
        var alternatives = new int[planningBudgets.AlternativeMaximumRoomCells.Count];
        for (var index = 0; index < alternatives.Length; index++)
            alternatives[index] = planningBudgets.AlternativeMaximumRoomCells[index];
        planningBudgets = planningBudgets with { AlternativeMaximumRoomCells = Array.AsReadOnly(alternatives) };
        var generatedWork = new KsProcgenGeneratedPlanningWork(planningBudgets, stageBudgets);
        KsProcgenOwnedNativeSearchResult? Attempt()
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested(); attempts++;
                if (!_prototypeManifestSystem.Matches(frozenDefinitions, out var issue, cancellationToken: cancellationToken))
                {
                    Record(KsProcgenNativeAttemptPhase.Generation, issue?.Code ?? "OwnedSearchContextDrift");
                    return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                }
                var allocationLimit = Math.Min(stageBudgets.MaximumSpawnedEntities,
                    Math.Min(KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage, nativeWork!.Remaining(KsProcgenSourceWorkKind.Allocations)));
                if (allocationLimit < 2)
                {
                    Record(KsProcgenNativeAttemptPhase.Generation, "OwnedSearchAllocationBudget");
                    return Result(KsProcgenSourceSearchStatus.PreparationFailed,
                        issue: new("OwnedSearchAllocationBudget", "No cumulative allocation allowance remains for another complete scene."),
                        stageResult: new(KsProcgenOwnedStageStatus.BudgetExceeded, new("OwnedSearchAllocationBudget",
                            "No cumulative allocation allowance remains for another complete scene."), null, null));
                }
                var remaining = generatedWork.RemainingPlacement with { MaximumSpawnedEntities = allocationLimit };
                var failure = PrepareScene(area.Request.CopyRequest(), area.Content.Theme.Id, out var prepared,
                    planningBudgets: generatedWork.RemainingPlanning, stageBudgets: remaining, content: area.Content,
                    cancellationToken: cancellationToken, utilityContent: area.UtilityContent, capturedDefinitions: frozenDefinitions,
                    candidateOrdinal: ordinal, nativeWork: nativeWork, generatedWork: generatedWork,
                    willObserveAtmosphere: willObserveAtmosphere);
                generatedWork.Charge(prepared, failure);
                if (failure != null)
                {
                    Record(KsProcgenNativeAttemptPhase.Generation, failure.Issue?.Code ?? "OwnedPreparationFailed");
                    return Result(failure.PendingCleanup != null ? KsProcgenSourceSearchStatus.CleanupFailed :
                        failure.Status == KsProcgenOwnedStageStatus.Cancelled ? KsProcgenSourceSearchStatus.Cancelled :
                        KsProcgenSourceSearchStatus.PreparationFailed, issue: failure.Issue, stageResult: failure) with { PendingCleanup = failure.PendingCleanup };
                }
                var materialized = MaterializePrepared(prepared!, cancellationToken: cancellationToken);
                stage = materialized.Stage;
                if (materialized.Status != KsProcgenOwnedStageStatus.PositionedPreview || stage == null)
                {
                    Record(KsProcgenNativeAttemptPhase.Generation, materialized.Issue?.Code ?? "OwnedMaterializationFailed");
                    return Result(materialized.PendingCleanup != null ? KsProcgenSourceSearchStatus.CleanupFailed :
                        materialized.Status == KsProcgenOwnedStageStatus.Cancelled ? KsProcgenSourceSearchStatus.Cancelled :
                        KsProcgenSourceSearchStatus.PreparationFailed, issue: materialized.Issue, stageResult: materialized) with { PendingCleanup = materialized.PendingCleanup };
                }
                var initialized = TryInitialize(stage, cancellationToken: cancellationToken);
                if (initialized.Status == KsProcgenOwnedStageStatus.InitializedPreview)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!_prototypeManifestSystem.Matches(frozenDefinitions, out issue, cancellationToken: cancellationToken))
                    {
                        Record(KsProcgenNativeAttemptPhase.Initialization, issue?.Code ?? "OwnedSearchContextDrift");
                        return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                    }
                    Record(KsProcgenNativeAttemptPhase.Accepted, null);
                    var retained = stage; stage = null;
                    return Result(KsProcgenSourceSearchStatus.Initialized, retained: retained,
                        stageResult: initialized with { Proposal = materialized.Proposal });
                }
                Record(KsProcgenNativeAttemptPhase.Initialization, initialized.Issue?.Code ?? "OwnedInitializationFailed");
                if (initialized.Status != KsProcgenOwnedStageStatus.Rejected || nativeWork.AllocationOverrun ||
                    !KsProcgenNativeRetryPolicy.GasInitialization(initialized.Issue?.Code ?? string.Empty))
                    return Result(initialized.Status == KsProcgenOwnedStageStatus.Cancelled ? KsProcgenSourceSearchStatus.Cancelled :
                        KsProcgenSourceSearchStatus.InitializationFailed, issue: initialized.Issue, stageResult: initialized with { Proposal = materialized.Proposal });
                if (!Retire(stage, out issue)) return Result(KsProcgenSourceSearchStatus.InitializationFailed,
                    issue: initialized.Issue, retained: stage, stageResult: initialized with { Proposal = materialized.Proposal }) with { CleanupIssue = issue };
                stage = null;
                reports[^1] = reports[^1] with { RetirementVerified = true };
                ordinal++;
                return null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (reports.Count < attempts) Record(KsProcgenNativeAttemptPhase.Aborted, "OwnedSearchCancelled");
                return Result(KsProcgenSourceSearchStatus.Cancelled, issue: new("OwnedSearchCancelled", "Native initialization search was cancelled."));
            }
            catch (Exception exception)
            {
                Log.Debug($"Pure native initialization search failed: {exception}");
                if (reports.Count < attempts) Record(KsProcgenNativeAttemptPhase.Aborted, "OwnedSearchEngineFailure");
                return Result(KsProcgenSourceSearchStatus.EngineFailure, issue: new("OwnedSearchEngineFailure", "Native initialization search failed."));
            }
        }
        KsProcgenOwnedNativeSearchResult Finish(KsProcgenOwnedNativeSearchResult result)
        {
            if (stage == null || result.CleanupIssue != null) return result;
            if (!Retire(stage, out var cleanupIssue)) return result with { Stage = stage, CleanupIssue = cleanupIssue };
            if (reports.Count > 0 && reports[^1].Ordinal == attempts)
                reports[^1] = reports[^1] with { RetirementVerified = true };
            return result with { AttemptReports = Array.AsReadOnly(reports.ToArray()) };
        }
        while (attempts < maximumAttempts)
        {
            var result = Attempt();
            if (result != null)
            {
                var completed = Finish(result);
                yield return new(attempts, completed.AttemptReports, completed);
                yield break;
            }
            // An attempt yields only after verified retirement. No live placement transaction
            // or held operation guard spans frames; the caller owns the captured inputs/ledgers.
            yield return new(attempts, Array.AsReadOnly(reports.ToArray()), null);
        }
        var exhausted = Result(KsProcgenSourceSearchStatus.AttemptLimit);
        yield return new(attempts, exhausted.AttemptReports, exhausted);
    }
}
