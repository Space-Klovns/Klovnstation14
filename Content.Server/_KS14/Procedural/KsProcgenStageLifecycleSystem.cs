using System.Threading;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural;

internal enum KsProcgenStageInitializationStatus : byte
{
    Initialized, InvalidInput, Rejected, BudgetExceeded, Cancelled, EngineFailure,
}

internal sealed record KsProcgenStageInitializationResult(KsProcgenStageInitializationStatus Status, string? IssueCode);

/// <summary>
/// One synchronous, paused initialization transaction. Kind-specific inspectors are transient
/// arguments, never retained session state. This does not isolate global initializer side effects
/// or authorize simulation, network visibility, utility operation or publication.
/// </summary>
public sealed partial class KsProcgenStageLifecycleSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;

    internal KsProcgenStageInitializationResult TryInitialize(KsProcgenStageHandle stage, string prefix,
        Func<bool, string?> inspect, CancellationToken cancellationToken)
    {
        KsProcgenStageInitializationResult Fail(KsProcgenStageInitializationStatus status, string code) => new(status, code);
        if (!_ownership.Owns(stage))
        {
            _ownership.RegisterOwnershipLoss(stage);
            return Fail(KsProcgenStageInitializationStatus.InvalidInput, prefix + "NotOwned");
        }
        if (stage.Kind == KsProcgenStageKind.Tiles)
            return Fail(KsProcgenStageInitializationStatus.InvalidInput, prefix + "InitializationUnsupported");
        if (!_operations.TryEnter(this))
            return Fail(KsProcgenStageInitializationStatus.InvalidInput, prefix + "OperationActive");
        var retained = false;
        try
        {
            if (stage is KsProcgenOwnedStage owned) _operations.SetSourceWork(this, owned.NativeWork);
            if (stage is KsProcgenSourceStage source) _operations.SetSourceWork(this, source.SourceWork);
            if (stage is KsProcgenHybridStage hybrid) _operations.SetSourceWork(this, hybrid.SourceWork);
            _operations.SetCapture(this, stage.SpawnedEntities);
            cancellationToken.ThrowIfCancellationRequested();
            if (_ownership.MapPauseIssue(stage, prefix) is { } pauseIssue)
                return Fail(KsProcgenStageInitializationStatus.Rejected, pauseIssue);
            var precondition = inspect(false);
            if (precondition != null)
                return Fail(KsProcgenStageInitializationStatus.Rejected, precondition);
            if (_ownership.PauseIssue(stage, prefix) is { } memberPauseIssue)
                return Fail(KsProcgenStageInitializationStatus.Rejected, memberPauseIssue);
            cancellationToken.ThrowIfCancellationRequested();
            if (!_ownership.Owns(stage))
                return Fail(KsProcgenStageInitializationStatus.Rejected, prefix + "OwnershipDrift");
            if (stage.InitializationPhase == KsProcgenStageInitializationPhase.Initialized)
            {
                retained = true;
                return new(KsProcgenStageInitializationStatus.Initialized, null);
            }
            if (stage.InitializationPhase != KsProcgenStageInitializationPhase.Uninitialized)
                return Fail(KsProcgenStageInitializationStatus.Rejected, prefix + "InitializationPhaseDrift");
            _maps.SetPaused(stage.MapId, true);
            stage.InitializationPhase = KsProcgenStageInitializationPhase.Initializing;
            _maps.InitializeMap(stage.MapId, unpause: false);
            // An initializer can retire the ownership component. Never revive that session or
            // certify completion on a replacement map, but still clean late recorded allocations.
            if (!_ownership.Owns(stage))
                return Fail(KsProcgenStageInitializationStatus.Rejected, prefix + "OwnershipDrift");
            stage.InitializationPhase = KsProcgenStageInitializationPhase.Initialized;
            cancellationToken.ThrowIfCancellationRequested();
            if (stage.SpawnedEntityCount > stage.MaxSpawnedEntities)
                return Fail(KsProcgenStageInitializationStatus.BudgetExceeded, prefix + "InitializationSpawnBudget");
            var verification = inspect(true);
            if (!_ownership.Owns(stage))
                return Fail(KsProcgenStageInitializationStatus.Rejected, prefix + "OwnershipDrift");
            if (verification != null)
                return Fail(KsProcgenStageInitializationStatus.Rejected, verification);
            cancellationToken.ThrowIfCancellationRequested();
            retained = true;
            return new(KsProcgenStageInitializationStatus.Initialized, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Fail(KsProcgenStageInitializationStatus.Cancelled, prefix + "InitializationCancelled");
        }
        catch (Exception)
        {
            return Fail(KsProcgenStageInitializationStatus.EngineFailure, prefix + "InitializationEngineFailure");
        }
        finally
        {
            _operations.SetCapture(this, null);
            try
            {
                // Exactly one cleanup attempt per failed transaction, even when inspection or
                // initialization threw. Already-retired retained handles may own late allocations.
                if (!retained)
                {
                    var sourceWork = stage switch
                    {
                        KsProcgenOwnedStage generated => generated.NativeWork,
                        KsProcgenSourceStage source => source.SourceWork,
                        KsProcgenHybridStage hybrid => hybrid.SourceWork,
                        _ => null,
                    };
                    try { _ownership.Release(stage, sourceWork: sourceWork); }
                    catch (Exception exception)
                    {
                        // Release registered the original handle before clearing ownership. Keep
                        // the initialization outcome; cleanup failure cannot erase that recovery.
                        Log.Debug($"Initialization retirement failed: {exception}");
                    }
                }
            }
            finally { _operations.Exit(this); }
        }
    }
}
