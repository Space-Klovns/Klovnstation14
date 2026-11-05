using System.Threading;
using System.Linq;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHybridSearchResult(KsProcgenSourceSearchStatus Status, int Attempts,
    KsProcgenHybridStage? Stage, KsProcgenRoomFixtureReport? Connectivity,
    KsProcgenSourceWorkLedger? Work, KsProcgenPackingSearchSession? Session, KsProcgenIssue? Issue);

public sealed partial class KsProcgenHybridStageSystem
{
    [Dependency] private KsProcgenRoomFixtureSystem _fixtures = default!;

    /// <summary>Retry complete combined scenes; never retain a successful source half after residual failure.</summary>
    internal KsProcgenHybridSearchResult SearchGeometry(KsProcgenProject project, string areaId,
        KsProcgenRoomMapManifest source, KsProcgenRoomEntityExtraction extraction, EntityUid actorUid,
        int maximumAttempts = 16, int maximumAllocations = 4096,
        KsProcgenLayoutInstantiationBudgets? sourceBudgets = null, KsProcgenOwnedPlanBudgets? planningBudgets = null,
        KsProcgenOwnedStageBudgets? generatedBudgets = null, KsProcgenSourceConnectivityBudgets? connectivity = null,
        CancellationToken cancellationToken = default)
    {
        sourceBudgets ??= new(); planningBudgets ??= new(); generatedBudgets ??= new(); connectivity ??= new();
        var attempts = 0; KsProcgenHybridStage? stage = null; KsProcgenSourceWorkLedger? work = null;
        KsProcgenPackingSearchSession? session = null;
        KsProcgenHybridSearchResult Result(KsProcgenSourceSearchStatus status, KsProcgenIssue? issue = null,
            KsProcgenRoomFixtureReport? report = null) => new(status, attempts, null, report, work, session, issue);
        if (_operations.Active || maximumAttempts is < 1 or > 64 || maximumAllocations is < 2 or > 16_384 || !Exists(actorUid) ||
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
                            cancellationToken: cancellationToken, packingSession: session, sourceWork: work, generatedWork: generatedWork))
                        return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                    var initialized = TryInitialize(stage!, cancellationToken: cancellationToken);
                    if (initialized.Status != KsProcgenStageInitializationStatus.Initialized)
                        return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.InitializationFailed,
                            issue: new(initialized.IssueCode ?? "HybridStageInitializationFailed", "Combined scene initialization failed."));
                    var observed = _fixtures.InspectHybridConnectivity(stage!, actorUid, budgets: connectivity);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (observed.Status == KsProcgenRoomFixtureStatus.Observed)
                    {
                        if (!session!.Accept(stage!.PackingDecision)) return Result(KsProcgenSourceSearchStatus.EngineFailure);
                        var retained = stage; stage = null;
                        return new(KsProcgenSourceSearchStatus.GeometryObserved, attempts, retained, observed, work, session, null);
                    }
                    if (observed.Status != KsProcgenRoomFixtureStatus.Rejected)
                        return Result(observed.Status == KsProcgenRoomFixtureStatus.UnsupportedContent
                            ? KsProcgenSourceSearchStatus.Unsupported : KsProcgenSourceSearchStatus.ObservationFailed, report: observed);
                    var rejected = stage!.PackingDecision;
                    if (!Discard(stage)) return Result(KsProcgenSourceSearchStatus.CleanupFailed);
                    stage = null;
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!session!.Reject(rejected, out issue)) return Result(KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                }
                return Result(KsProcgenSourceSearchStatus.AttemptLimit);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { return Result(KsProcgenSourceSearchStatus.Cancelled); }
            catch (Exception exception)
            {
                Log.Debug($"Combined hybrid search failed: {exception}");
                return Result(KsProcgenSourceSearchStatus.EngineFailure);
            }
        }
        return FinishSearchCleanup(Execute(), stage);
    }

    /// <summary>Return any still-active cleanup ownership so callers can retry after contention ends.</summary>
    internal KsProcgenHybridSearchResult FinishSearchCleanup(KsProcgenHybridSearchResult result, KsProcgenHybridStage? stage)
    {
        if (stage == null) return result;
        try
        {
            if (!Discard(stage) && stage.Active) return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage };
        }
        catch (Exception exception)
        {
            Log.Debug($"Combined hybrid cleanup failed: {exception}");
            return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed, Stage = stage.Active ? stage : null };
        }
        return result with { Stage = null };
    }
}
