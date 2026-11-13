using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenOwnedNativeSearchResult(KsProcgenSourceSearchStatus Status, int Attempts,
    KsProcgenOwnedStage? Stage, KsProcgenIssue? Issue, IReadOnlyList<KsProcgenNativeSearchAttempt> AttemptReports,
    KsProcgenSourceWorkLedger? NativeWork)
{
    internal KsProcgenProvisionalCleanup? PendingCleanup { get; init; }
}

public sealed partial class KsProcgenOwnedStageSystem
{
    /// <summary>Bounded pure native initialization search; actor access and publication remain unverified.</summary>
    internal KsProcgenOwnedNativeSearchResult SearchInitialization(KsProcgenProjectArea area,
        KsProcgenPrototypeManifest definitions, int maximumAttempts = 16, int maximumAllocations = 4096,
        KsProcgenOwnedPlanBudgets? planningBudgets = null, KsProcgenOwnedStageBudgets? stageBudgets = null,
        CancellationToken cancellationToken = default)
    {
        var attempts = 0;
        var ordinal = 0;
        var reports = new List<KsProcgenNativeSearchAttempt>();
        KsProcgenOwnedStage? stage = null;
        KsProcgenSourceWorkLedger? nativeWork = null;
        KsProcgenOwnedNativeSearchResult Result(KsProcgenSourceSearchStatus status, KsProcgenIssue? issue = null,
            KsProcgenOwnedStage? retained = null) => new(status, attempts, retained, issue,
                Array.AsReadOnly(reports.ToArray()), nativeWork);
        void Record(KsProcgenNativeAttemptPhase phase, string? code) => reports.Add(new(attempts, phase, code, false, false)
            { ProceduralCandidateOrdinal = ordinal });
        if (_operations.Active || area == null || definitions == null || area.Library != null ||
            area.Request.CopyRequest().Mode != KsProcgenMode.Procedural || maximumAttempts is < 1 or > 64 ||
            maximumAllocations is < 2 or > 16_384)
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        if (PendingCleanupFailure() is { } pendingFailure)
            return Result(KsProcgenSourceSearchStatus.CleanupFailed, issue: pendingFailure.Issue) with
                { PendingCleanup = pendingFailure.PendingCleanup };
        planningBudgets ??= new(); stageBudgets ??= new() { PrototypeCapture = definitions.Limits };
        if (planningBudgets.AlternativeMaximumRoomCells == null || planningBudgets.AlternativeMaximumRoomCells.Count > 63 ||
            stageBudgets.PrototypeCapture == null || stageBudgets.MaximumTerrainCells is < 1 or > 65_536 ||
            stageBudgets.MaximumSpawnedEntities is < 1 or > KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage ||
            stageBudgets.MaximumPlacementWork is < 0 or > 131_072 || stageBudgets.MaximumPrototypeImageCharacters is < 0 or > 67_108_864 ||
            stageBudgets.MaximumElectricalWork is < 0 or > 1_000_000)
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        if (!KsProcgenSourceWorkLedger.TryCreate(new(), maximumAllocations, out nativeWork))
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        var generatedWork = new KsProcgenGeneratedPlanningWork(planningBudgets, stageBudgets);
        KsProcgenOwnedNativeSearchResult Execute()
        {
            try
            {
                while (attempts < maximumAttempts)
                {
                    cancellationToken.ThrowIfCancellationRequested(); attempts++;
                    if (!_prototypeManifestSystem.Matches(definitions, out var issue, cancellationToken: cancellationToken))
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
                            issue: new("OwnedSearchAllocationBudget", "No cumulative allocation allowance remains for another complete scene."));
                    }
                    var remaining = generatedWork.RemainingPlacement with { MaximumSpawnedEntities = allocationLimit };
                    var failure = PrepareScene(area.Request.CopyRequest(), area.Content.Theme.Id, out var prepared,
                        planningBudgets: generatedWork.RemainingPlanning, stageBudgets: remaining, content: area.Content,
                        cancellationToken: cancellationToken, utilityContent: area.UtilityContent, capturedDefinitions: definitions,
                        candidateOrdinal: ordinal, nativeWork: nativeWork, generatedWork: generatedWork);
                    generatedWork.Charge(prepared, failure);
                    if (failure != null)
                    {
                        Record(KsProcgenNativeAttemptPhase.Generation, failure.Issue?.Code ?? "OwnedPreparationFailed");
                        return Result(failure.PendingCleanup != null ? KsProcgenSourceSearchStatus.CleanupFailed :
                            failure.Status == KsProcgenOwnedStageStatus.Cancelled ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.PreparationFailed, issue: failure.Issue) with { PendingCleanup = failure.PendingCleanup };
                    }
                    var materialized = MaterializePrepared(prepared!, cancellationToken: cancellationToken);
                    stage = materialized.Stage;
                    if (materialized.Status != KsProcgenOwnedStageStatus.PositionedPreview || stage == null)
                    {
                        Record(KsProcgenNativeAttemptPhase.Generation, materialized.Issue?.Code ?? "OwnedMaterializationFailed");
                        return Result(materialized.PendingCleanup != null ? KsProcgenSourceSearchStatus.CleanupFailed :
                            materialized.Status == KsProcgenOwnedStageStatus.Cancelled ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.PreparationFailed, issue: materialized.Issue) with { PendingCleanup = materialized.PendingCleanup };
                    }
                    var initialized = TryInitialize(stage, cancellationToken: cancellationToken);
                    if (initialized.Status == KsProcgenOwnedStageStatus.InitializedPreview)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!_prototypeManifestSystem.Matches(definitions, out issue, cancellationToken: cancellationToken))
                        {
                            Record(KsProcgenNativeAttemptPhase.Initialization, issue?.Code ?? "OwnedSearchContextDrift");
                            return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                        }
                        Record(KsProcgenNativeAttemptPhase.Accepted, null);
                        var retained = stage; stage = null;
                        return Result(KsProcgenSourceSearchStatus.Initialized, retained: retained);
                    }
                    Record(KsProcgenNativeAttemptPhase.Initialization, initialized.Issue?.Code ?? "OwnedInitializationFailed");
                    if (initialized.Status != KsProcgenOwnedStageStatus.Rejected || nativeWork.AllocationOverrun ||
                        !KsProcgenNativeRetryPolicy.GasInitialization(initialized.Issue?.Code ?? string.Empty))
                        return Result(initialized.Status == KsProcgenOwnedStageStatus.Cancelled ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.InitializationFailed, issue: initialized.Issue);
                    if (!Discard(stage, out issue)) return Result(KsProcgenSourceSearchStatus.CleanupFailed, issue: issue);
                    stage = null;
                    reports[^1] = reports[^1] with { RetirementVerified = true };
                    ordinal++;
                }
                return Result(KsProcgenSourceSearchStatus.AttemptLimit);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (reports.Count < attempts) Record(KsProcgenNativeAttemptPhase.Aborted, "OwnedSearchCancelled");
                return Result(KsProcgenSourceSearchStatus.Cancelled);
            }
            catch (Exception exception)
            {
                Log.Debug($"Pure native initialization search failed: {exception}");
                if (reports.Count < attempts) Record(KsProcgenNativeAttemptPhase.Aborted, "OwnedSearchEngineFailure");
                return Result(KsProcgenSourceSearchStatus.EngineFailure);
            }
        }
        var result = Execute();
        if (stage == null) return result;
        try
        {
            if (!Discard(stage, out var cleanupIssue)) return result with
                { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage, Issue = cleanupIssue };
        }
        catch (Exception exception)
        {
            Log.Debug($"Pure native search cleanup failed: {exception}");
            return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage,
                Issue = new("OwnedSearchCleanupFailure", "Cleanup threw before captured retirement could be verified.") };
        }
        if (reports.Count > 0 && reports[^1].Ordinal == attempts)
            reports[^1] = reports[^1] with { RetirementVerified = true };
        return result with { AttemptReports = Array.AsReadOnly(reports.ToArray()) };
    }
}
