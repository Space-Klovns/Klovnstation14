using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal enum KsProcgenSourceSearchStatus : byte
{
    GeometryObserved, InvalidInput, PreparationFailed, InitializationFailed, ObservationFailed,
    Unsupported, AttemptLimit, Cancelled, EngineFailure, CleanupFailed, Initialized,
}

/// <summary>Internal source-only result; successful geometry does not certify doors, hulls or residual materialization.</summary>
internal sealed record KsProcgenSourceSearchResult(KsProcgenSourceSearchStatus Status, int Attempts,
    KsProcgenSourceStage? Stage, KsProcgenSourceConnectivityReport? Connectivity,
    KsProcgenSourceWorkLedger? Work, KsProcgenPackingSearchSession? Session, KsProcgenIssue? Issue)
{
    internal KsProcgenProvisionalCleanup? PendingCleanup { get; init; }
}

public sealed partial class KsProcgenSourceStageSystem
{
    [Dependency] private KsProcgenRoomFixtureSystem _fixtures = default!;

    /// <summary>
    /// Retry complete native geometric rejections with one search session and nonrefundable work ledger.
    /// Unknown preparation/startup failures abort; operational doors require a separate validation phase.
    /// </summary>
    internal KsProcgenSourceSearchResult SearchSourceGeometry(KsProcgenProject project, string areaId,
        KsProcgenRoomMapManifest source, KsProcgenRoomEntityExtraction extraction, EntityUid actorUid, string networkId,
        int maximumAttempts = 16, int maximumAllocations = 4096,
        KsProcgenLayoutInstantiationBudgets? preparation = null, KsProcgenSourceConnectivityBudgets? connectivity = null,
        CancellationToken cancellationToken = default) =>
        SearchSource(project, areaId, source, extraction, actorUid, networkId, maximumAttempts, maximumAllocations,
            preparation, connectivity, cancellationToken);

    internal KsProcgenSourceSearchResult SearchInitialization(KsProcgenProject project, string areaId,
        KsProcgenRoomMapManifest source, KsProcgenRoomEntityExtraction extraction, int maximumAllocations,
        CancellationToken cancellationToken = default) =>
        SearchSource(project, areaId, source, extraction, null, null, 16, maximumAllocations, null, null, cancellationToken);

    private KsProcgenSourceSearchResult SearchSource(KsProcgenProject project, string areaId,
        KsProcgenRoomMapManifest source, KsProcgenRoomEntityExtraction extraction, EntityUid? actorUid, string? networkId,
        int maximumAttempts, int maximumAllocations, KsProcgenLayoutInstantiationBudgets? preparation,
        KsProcgenSourceConnectivityBudgets? connectivity, CancellationToken cancellationToken)
    {
        var attempts = 0; KsProcgenSourceStage? stage = null; KsProcgenSourceWorkLedger? work = null;
        KsProcgenPackingSearchSession? session = null;
        KsProcgenSourceSearchResult Result(KsProcgenSourceSearchStatus status, KsProcgenIssue? issue = null,
            KsProcgenSourceConnectivityReport? report = null)
        {
            var pending = PendingCleanup.FirstOrDefault();
            return new(pending == null ? status : KsProcgenSourceSearchStatus.CleanupFailed,
                attempts, null, report, work, session, issue) { PendingCleanup = pending };
        }
        if (PendingCleanup.Count != 0)
            return Result(KsProcgenSourceSearchStatus.CleanupFailed,
                issue: new("SourceProvisionalRecoveryRequired", "An earlier source allocation still requires recovery."));
        if (_operations.Active || maximumAttempts is < 1 or > 64 || maximumAllocations is < 2 or > 16_384 ||
            actorUid is { } actor && (string.IsNullOrWhiteSpace(networkId) || networkId.Length > 256 || !Exists(actor)))
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        preparation ??= new(); connectivity ??= new();
        if (preparation.Packing == null) return Result(KsProcgenSourceSearchStatus.InvalidInput);
        // Records freeze native allowances; Packing is mutable and needs its own value copy.
        preparation = preparation with { Packing = preparation.Packing.Copy() };
        if (!KsProcgenSourceWorkLedger.TryCreate(preparation, maximumAllocations, out work, connectivity: connectivity))
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        KsProcgenSourceSearchResult Execute()
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_layouts.TryCreatePackingSession(project, areaId, source, extraction, preparation, work!,
                        out session, out var issue, cancellationToken: cancellationToken))
                    return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                while (attempts < maximumAttempts)
                {
                    cancellationToken.ThrowIfCancellationRequested(); attempts++;
                    if (!TryGenerate(project, areaId, source, extraction, out stage, out issue,
                            maximumAllocations: Math.Min(256, maximumAllocations), budgets: preparation,
                            cancellationToken: cancellationToken, packingSession: session, sourceWork: work))
                    {
                        if (stage == null && !cancellationToken.IsCancellationRequested && !work!.AllocationOverrun &&
                            PendingCleanup.Count == 0 && KsProcgenNativeRetryPolicy.GeometryConflict(issue?.Code) &&
                            session!.PendingSelection is { } pending)
                        {
                            if (!session.Reject(pending, out issue))
                                return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                            continue;
                        }
                        return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                    }
                    var initialized = TryInitialize(stage!, cancellationToken: cancellationToken);
                    if (initialized.Status != KsProcgenStageInitializationStatus.Initialized)
                    {
                        if (!cancellationToken.IsCancellationRequested && !work!.AllocationOverrun &&
                            initialized.Status == KsProcgenStageInitializationStatus.Rejected &&
                            KsProcgenNativeRetryPolicy.GeometryConflict(initialized.IssueCode))
                        {
                            var failedCover = stage!.PackingDecision;
                            if (!Discard(stage, out issue)) return Result(KsProcgenSourceSearchStatus.CleanupFailed, issue: issue);
                            stage = null;
                            cancellationToken.ThrowIfCancellationRequested();
                            if (!session!.Reject(failedCover, out issue))
                                return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                            continue;
                        }
                        return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.InitializationFailed,
                            issue: new(initialized.IssueCode ?? "SourceSearchInitializationFailed", "Source attempt initialization failed."));
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    if (actorUid == null)
                    {
                        if (!session!.Accept(stage!.PackingDecision)) return Result(KsProcgenSourceSearchStatus.EngineFailure);
                        var retained = stage; stage = null;
                        return new(KsProcgenSourceSearchStatus.Initialized, attempts, retained, null, work, session, null);
                    }
                    var observed = _fixtures.InspectSourceLayoutConnectivity(stage!, actorUid.Value, networkId!, budgets: connectivity);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (observed.Observation.Status == KsProcgenRoomFixtureStatus.Observed)
                    {
                        if (!session!.Accept(stage!.PackingDecision)) return Result(KsProcgenSourceSearchStatus.EngineFailure);
                        var retained = stage; stage = null;
                        return new(KsProcgenSourceSearchStatus.GeometryObserved, attempts, retained, observed, work, session, null);
                    }
                    if (observed.Observation.Status != KsProcgenRoomFixtureStatus.Rejected)
                        return Result(observed.Observation.Status == KsProcgenRoomFixtureStatus.UnsupportedContent
                            ? KsProcgenSourceSearchStatus.Unsupported : KsProcgenSourceSearchStatus.ObservationFailed, report: observed);
                    var rejected = stage!.PackingDecision;
                    if (!Discard(stage, out issue)) return Result(KsProcgenSourceSearchStatus.CleanupFailed, issue: issue);
                    stage = null;
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!session!.Reject(rejected, out issue))
                        return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                }
                return Result(KsProcgenSourceSearchStatus.AttemptLimit);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { return Result(KsProcgenSourceSearchStatus.Cancelled); }
            catch (Exception exception)
            {
                Log.Debug($"Source geometry search failed: {exception}");
                return Result(KsProcgenSourceSearchStatus.EngineFailure);
            }
        }
        return FinishSearchCleanup(Execute(), stage);
    }

    /// <summary>Return unverified cleanup ownership, including already-inactive handles.</summary>
    internal KsProcgenSourceSearchResult FinishSearchCleanup(KsProcgenSourceSearchResult result, KsProcgenSourceStage? stage)
    {
        if (stage != null)
        {
            try
            {
                if (!Discard(stage, out var cleanupIssue))
                    return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage, Issue = cleanupIssue };
            }
            catch (Exception exception)
            {
                Log.Debug($"Source geometry search cleanup failed: {exception}");
                return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage,
                    Issue = new("SourceStageCleanupFailure", "Cleanup threw before captured retirement could be verified.") };
            }
        }
        return stage == null ? result : result with { Stage = null };
    }
}
