using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;

namespace Content.Server._KS14.Procedural;

internal enum KsProcgenSourceSearchStatus : byte
{
    GeometryObserved, InvalidInput, PreparationFailed, InitializationFailed, ObservationFailed,
    Unsupported, AttemptLimit, Cancelled, EngineFailure, CleanupFailed,
}

/// <summary>Internal source-only result; successful geometry does not certify doors, hulls or residual materialization.</summary>
internal sealed record KsProcgenSourceSearchResult(KsProcgenSourceSearchStatus Status, int Attempts,
    KsProcgenSourceStage? Stage, KsProcgenSourceConnectivityReport? Connectivity,
    KsProcgenSourceWorkLedger? Work, KsProcgenPackingSearchSession? Session, KsProcgenIssue? Issue);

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
        CancellationToken cancellationToken = default)
    {
        var attempts = 0; KsProcgenSourceStage? stage = null; KsProcgenSourceWorkLedger? work = null;
        KsProcgenPackingSearchSession? session = null;
        KsProcgenSourceSearchResult Result(KsProcgenSourceSearchStatus status, KsProcgenIssue? issue = null,
            KsProcgenSourceConnectivityReport? report = null) => new(status, attempts, null, report, work, session, issue);
        if (_operations.Active || maximumAttempts is < 1 or > 64 || maximumAllocations is < 2 or > 16_384 ||
            string.IsNullOrWhiteSpace(networkId) || networkId.Length > 256 || !Exists(actorUid))
            return Result(KsProcgenSourceSearchStatus.InvalidInput);
        preparation ??= new(); connectivity ??= new();
        if (preparation.Packing == null) return Result(KsProcgenSourceSearchStatus.InvalidInput);
        // Records freeze native allowances; Packing is mutable and needs its own value copy.
        var packingLimits = preparation.Packing;
        preparation = preparation with { Packing = new()
        {
            MaxSearchNodes = packingLimits.MaxSearchNodes, MaxCandidateProbes = packingLimits.MaxCandidateProbes,
            MaxSearchDepth = packingLimits.MaxSearchDepth, MaxRouteExpandedCells = packingLimits.MaxRouteExpandedCells,
            MaxRoomTransitWork = packingLimits.MaxRoomTransitWork, MaxRejectionWork = packingLimits.MaxRejectionWork,
            PreferredPrefabCoveragePercent = packingLimits.PreferredPrefabCoveragePercent,
        } };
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
                        return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.PreparationFailed, issue: issue);
                    var initialized = TryInitialize(stage!, cancellationToken: cancellationToken);
                    if (initialized.Status != KsProcgenStageInitializationStatus.Initialized)
                        return Result(cancellationToken.IsCancellationRequested ? KsProcgenSourceSearchStatus.Cancelled :
                            KsProcgenSourceSearchStatus.InitializationFailed,
                            issue: new(initialized.IssueCode ?? "SourceSearchInitializationFailed", "Source attempt initialization failed."));
                    cancellationToken.ThrowIfCancellationRequested();
                    if (stage!.Rooms.SelectMany(room => room.Instance.Members.Values).Any(HasComp<DoorComponent>))
                        return Result(KsProcgenSourceSearchStatus.Unsupported,
                            issue: new("SourceSearchOperationalDoorsRequired", "Paused door geometry cannot establish operational accessibility."));
                    var observed = _fixtures.InspectSourceLayoutConnectivity(stage, actorUid, networkId, budgets: connectivity);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (observed.Observation.Status == KsProcgenRoomFixtureStatus.Observed)
                    {
                        if (!session!.Accept(stage.PackingDecision)) return Result(KsProcgenSourceSearchStatus.EngineFailure);
                        var retained = stage; stage = null;
                        return new(KsProcgenSourceSearchStatus.GeometryObserved, attempts, retained, observed, work, session, null);
                    }
                    if (observed.Observation.Status != KsProcgenRoomFixtureStatus.Rejected)
                        return Result(KsProcgenSourceSearchStatus.ObservationFailed, report: observed);
                    var rejected = stage.PackingDecision;
                    if (!Discard(stage)) return Result(KsProcgenSourceSearchStatus.CleanupFailed);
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
        var result = Execute();
        if (stage != null)
        {
            try
            {
                if (!Discard(stage) && stage.Active)
                    return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed };
            }
            catch (Exception exception)
            {
                Log.Debug($"Source geometry search cleanup failed: {exception}");
                return result with { Status = KsProcgenSourceSearchStatus.CleanupFailed };
            }
        }
        return result;
    }
}
