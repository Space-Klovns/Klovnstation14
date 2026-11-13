using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.GameTicking;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Request-owned complete scene preview. Plans and freezes before allocating, then uses the common
/// allocation capture, assembly placement, ownership and paused initialization transaction.
/// No public mutable proposal is accepted as write authority. Simulation/publication are separate.
/// </summary>
public sealed partial class KsProcgenOwnedStageSystem : EntitySystem
{
    [Dependency] private KsProcgenPlanningSystem _planning = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenAssemblyPlacementSystem _placement = default!;
    [Dependency] private KsProcgenStageLifecycleSystem _lifecycle = default!;
    [Dependency] private KsProcgenOwnedAtmosphereSystem _ownedAtmosphere = default!;
    [Dependency] private KsProcgenOwnedElectricalSystem _ownedElectrical = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transforms = default!;
    [Dependency] private ITileDefinitionManager _tileDefinitions = default!;
    [Dependency] private KsProcgenPrototypeManifestSystem _prototypeManifestSystem = default!;

    public int RetainedStageCount => _ownership.Count(KsProcgenStageKind.Owned);

    /// <summary>Use both captured theme catalogs; a project preview must not recapture loaded packs.</summary>
    public KsProcgenOwnedStageResult TryGenerate(KsProcgenProjectArea area,
        KsProcgenOwnedPlanBudgets? planningBudgets = null, KsProcgenOwnedStageBudgets? stageBudgets = null,
        CancellationToken cancellationToken = default, KsProcgenPrototypeManifest? capturedDefinitions = null)
    {
        if (area == null) return Failure(KsProcgenOwnedStageStatus.InvalidInput, "InvalidOwnedProjectArea");
        if (area.Library != null) return Failure(KsProcgenOwnedStageStatus.UnsupportedContent, "OwnedProjectLibraryUnsupported");
        if ((area.Request.Electrical ?? area.Content.Theme.Electrical)?.Distribution != null && area.UtilityContent == null)
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, "OwnedProjectUtilityCatalogRequired");
        return TryGenerate(area.Request.CopyRequest(), area.Content.Theme.Id, planningBudgets: planningBudgets,
            stageBudgets: stageBudgets, content: area.Content, cancellationToken: cancellationToken, utilityContent: area.UtilityContent,
            capturedDefinitions: capturedDefinitions);
    }

    public KsProcgenOwnedStageResult TryGenerate(KsProcgenRequest request, string themeId,
        KsProcgenOwnedPlanBudgets? planningBudgets = null, KsProcgenOwnedStageBudgets? stageBudgets = null,
        KsProcgenThemeCatalog? content = null, CancellationToken cancellationToken = default, KsProcgenThemeCatalog? utilityContent = null,
        KsProcgenPrototypeManifest? capturedDefinitions = null)
    {
        var failure = PrepareScene(request, themeId, out var prepared, planningBudgets: planningBudgets,
            stageBudgets: stageBudgets, content: content, cancellationToken: cancellationToken, utilityContent: utilityContent,
            capturedDefinitions: capturedDefinitions);
        return failure ?? MaterializePrepared(prepared!, cancellationToken: cancellationToken);
    }

    private KsProcgenOwnedStageResult Allocate(KsProcgenRequestSnapshot request,
        KsProcgenOwnedInteriorResult proposal, KsProcgenOwnedScene scene, KsProcgenPrototypeManifest prototypes, KsProcgenOwnedStageBudgets budgets,
        CancellationToken cancellationToken, KsProcgenSourceWorkLedger? nativeWork, KsProcgenGeneratedPlanningWork? generatedWork)
    {
        if (PendingCleanupFailure() is { } pendingFailure) return pendingFailure;
        if (!_operations.TryEnter(this)) return Failure(KsProcgenOwnedStageStatus.InvalidInput, "OwnedStageOperationActive");
        var mapId = MapId.Nullspace;
        var mapUid = EntityUid.Invalid;
        var allocations = new List<EntityUid>();
        var retained = false;
        KsProcgenOwnedStageResult result;
        KsProcgenProvisionalCleanup? pendingCleanup = null;
        KsProcgenOwnedStageResult Execute()
        {
            _operations.SetSourceWork(this, nativeWork);
            _operations.SetCapture(this, allocations);
            cancellationToken.ThrowIfCancellationRequested();
            mapUid = _maps.CreateMap(out mapId, runMapInit: false);
            _maps.SetPaused(mapId, true);
            if (allocations.Count >= budgets.MaximumSpawnedEntities)
                return Failure(KsProcgenOwnedStageStatus.BudgetExceeded, "OwnedStageSpawnBudget", proposal: proposal);
            var grid = _maps.CreateGridEntity(mapId);
            // Disconnected requested islands are intentional in a paused preview. Incremental
            // tile writes must not split/reparent the coordinate frame during construction.
            grid.Comp.CanSplit = false;
            if (!_prototypeManifestSystem.Matches(prototypes, out var manifestIssue))
                return Failure(KsProcgenOwnedStageStatus.Rejected, manifestIssue!.Code, proposal: proposal);
            var placementFailure = PlaceScene(scene, prototypes, proposal, grid, allocations, budgets.MaximumSpawnedEntities,
                out var entities, out var assemblies, cancellationToken);
            if (placementFailure != null) return placementFailure;
            cancellationToken.ThrowIfCancellationRequested();
            var stage = new KsProcgenOwnedStage(mapId, mapUid, grid.Owner, request, proposal.SemanticHash, scene, proposal.Gas, proposal.Electrical, budgets.MaximumElectricalWork,
                prototypes, allocations, budgets.MaximumSpawnedEntities, entities.AsReadOnly(), assemblies.AsReadOnly(),
                nativeWork: nativeWork, generatedWork: generatedWork);
            var contentsIssue = ContentsIssue(stage);
            if (contentsIssue != null) return Failure(KsProcgenOwnedStageStatus.Rejected, contentsIssue, proposal: proposal);
            var positioned = new KsProcgenOwnedStageResult(KsProcgenOwnedStageStatus.PositionedPreview, null, stage, proposal);
            _ownership.Attach(stage);
            retained = true;
            return positioned;
        }
        try { result = Execute(); }
        catch (KsProcgenCapturedPrototypeException exception)
        { result = Failure(KsProcgenOwnedStageStatus.Rejected, exception.Code, proposal: proposal); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { result = Failure(KsProcgenOwnedStageStatus.Cancelled, "OwnedStageCancelled", proposal: proposal); }
        catch (Exception exception)
        {
            Log.Debug($"Procedural materialization failed: {exception}");
            result = Failure(KsProcgenOwnedStageStatus.EngineFailure, "OwnedStageEngineFailure", proposal: proposal);
        }
        finally
        {
            _operations.SetCapture(this, null);
            try
            {
                if (!retained)
                    pendingCleanup = _provisionalCleanup.RecoverFailed(this, mapId, mapUid, allocations, nativeWork, request.RequestId);
            }
            finally { _operations.Exit(this); }
        }
        if (pendingCleanup != null) return result with { PendingCleanup = pendingCleanup };
        return result;
    }

    public bool Verify(KsProcgenOwnedStage stage) => _ownership.Owns(stage) && ContentsIssue(stage) == null &&
        _ownedAtmosphere.InitializeOrVerify(stage, afterMapInitialization: false, out _) == null &&
        _ownedElectrical.Inspect(stage, stage.InitialElectrical, false, stage.MaximumElectricalWork, out _, out _) == null;

    private string? ContentsIssue(KsProcgenOwnedStage stage) =>
        InspectScene(stage, stage.MaxSpawnedEntities, out _, out _);

    /// <summary>Share the verified complete map walk with bounded physics observers.</summary>
    internal string? InspectScene(KsProcgenOwnedStage stage, int maximumScannedEntities,
        out List<EntityUid> members, out int scannedEntities)
    {
        members = new(); scannedEntities = 0;
        if (stage.WasRetained && !_ownership.Owns(stage)) return "OwnedStageNotOwned";
        var initialized = stage.InitializationPhase == KsProcgenStageInitializationPhase.Initialized;
        if (stage.NativeWork?.AllocationOverrun == true || stage.SpawnedEntityCount > stage.MaxSpawnedEntities) return "OwnedStageSpawnBudget";
        if (!_prototypeManifestSystem.Matches(stage.Prototypes, out _)) return "OwnedStagePrototypeDrift";
        if (!_maps.TryGetMap(stage.MapId, out var mapUid) || mapUid != stage.MapUid ||
            EntityManager.IsQueuedForDeletion(stage.MapUid) || !_maps.IsPaused(stage.MapId) ||
            _maps.IsInitialized(stage.MapId) != initialized ||
            Transform(stage.MapUid).LocalPosition != Vector2.Zero || Transform(stage.MapUid).LocalRotation != Angle.Zero)
            return "OwnedStageMapDrift";
        if (!TryComp<MapGridComponent>(stage.GridUid, out var grid) || grid.TileSize != 1 || grid.CanSplit ||
            EntityManager.IsQueuedForDeletion(stage.GridUid) ||
            !TryComp(stage.GridUid, out TransformComponent? gridTransform) || gridTransform.ParentUid != mapUid ||
            gridTransform.LocalPosition != Vector2.Zero || gridTransform.LocalRotation != Angle.Zero ||
            _maps.GetFilledTileCount((stage.GridUid, grid)) != stage.Scene.Tiles.Count)
            return "OwnedStageTerrainDrift";
        foreach (var tile in stage.Scene.Tiles)
            if (_maps.GetTileRef(stage.GridUid, grid, tile.Cell).Tile.TypeId != tile.TileId) return "OwnedStageTerrainDrift";
        var treeIssue = _ownership.InspectMapMembers(stage, Math.Min(stage.MaxSpawnedEntities, maximumScannedEntities),
            "OwnedStage", out members, out scannedEntities, sourceWork: stage.NativeWork);
        if (treeIssue != null) return treeIssue;
        var present = members.ToHashSet();
        foreach (var uid in stage.SpawnedEntities)
        {
            if (!Exists(uid)) continue;
            if (!present.Contains(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !TryComp(uid, out MetaDataComponent? metadata) || metadata.EntityLifeStage !=
                    (initialized ? EntityLifeStage.MapInitialized : EntityLifeStage.Initialized))
                return "OwnedStageGeneratedEntityDrift";
        }
        var memberIssue = InspectSceneMembers(stage.Scene, stage.Prototypes, stage.GridUid, stage.Entities, stage.Assemblies, initialized);
        if (memberIssue != null) return memberIssue;
        return _ownership.PauseIssue(stage, "OwnedStage");
    }

    public KsProcgenOwnedStageResult TryInitialize(KsProcgenOwnedStage stage, CancellationToken cancellationToken = default)
    {
        KsProcgenInitialAtmosphereReceipt? preparedReceipt = null;
        KsProcgenInitialElectricalReceipt? preparedElectrical = null;
        var electricalWork = 0;
        string? InspectElectrical(bool rebuild)
        {
            var issue = _ownedElectrical.Inspect(stage, stage.InitialElectrical ?? preparedElectrical, rebuild,
                stage.GeneratedWork?.RemainingElectricalWork ?? stage.MaximumElectricalWork - electricalWork,
                out var receipt, out var work, cancellationToken: cancellationToken,
                captureObservation: stage.InitialElectrical == null);
            electricalWork += work; preparedElectrical = receipt ?? preparedElectrical;
            if (stage.GeneratedWork?.SpendElectrical(work) == false) return "OwnedElectricalWorkBudget";
            return issue;
        }
        var result = _lifecycle.TryInitialize(stage, "OwnedStage", afterInitialization =>
        {
            var issue = ContentsIssue(stage);
            if (issue != null) return issue;
            issue = InspectElectrical(afterInitialization);
            if (issue != null) return issue;
            if (stage.Gas != null)
            {
                if (stage.GeneratedWork?.SpendGas(stage.Scene.Tiles.Count) == false) return "OwnedGasWorkBudget";
                issue = _ownedAtmosphere.InitializeOrVerify(stage, afterInitialization, out var receipt);
                preparedReceipt = receipt ?? preparedReceipt;
                if (issue != null) return issue;
            }
            issue = ContentsIssue(stage);
            if (issue != null) return issue;
            // Gas/native callbacks cannot invalidate earlier wiring and still publish a receipt.
            return afterInitialization && stage.Electrical != null ? InspectElectrical(false) : null;
        }, cancellationToken);
        // Publication of evidence follows the lifecycle's final cancellation/ownership checks.
        if (result.Status == KsProcgenStageInitializationStatus.Initialized)
        {
            stage.InitialAtmosphere ??= preparedReceipt;
            stage.InitialElectrical ??= preparedElectrical?.WithWork(electricalWork);
        }
        return result.Status == KsProcgenStageInitializationStatus.Initialized
            ? new(KsProcgenOwnedStageStatus.InitializedPreview, null, stage, null)
            : Failure(stage.Electrical != null && result.IssueCode?.EndsWith("Budget", StringComparison.Ordinal) == true
                ? KsProcgenOwnedStageStatus.BudgetExceeded : result.Status switch
            {
                KsProcgenStageInitializationStatus.InvalidInput => KsProcgenOwnedStageStatus.InvalidInput,
                KsProcgenStageInitializationStatus.BudgetExceeded => KsProcgenOwnedStageStatus.BudgetExceeded,
                KsProcgenStageInitializationStatus.Cancelled => KsProcgenOwnedStageStatus.Cancelled,
                KsProcgenStageInitializationStatus.EngineFailure => KsProcgenOwnedStageStatus.EngineFailure,
                _ => KsProcgenOwnedStageStatus.Rejected,
            }, result.IssueCode!);
    }

    public bool Discard(KsProcgenOwnedStage stage) => Discard(stage, out _, chargeSearchWork: false);

    internal bool Discard(KsProcgenOwnedStage stage, out KsProcgenIssue? issue, bool chargeSearchWork = true)
    {
        issue = null;
        if (!stage.WasRetained || !_operations.TryEnter(this))
        { issue = new("OwnedStageCleanupContext", "Captured stage cleanup is unavailable in the current ownership/operation context."); return false; }
        try
        {
            _operations.SetSourceWork(this, stage.NativeWork);
            _ownership.Release(stage, sourceWork: chargeSearchWork ? stage.NativeWork : null);
            if (_ownership.RetirementIssue(stage, sourceWork: chargeSearchWork ? stage.NativeWork : null) is not { } code) return true;
            issue = new(code, "The captured map and all recorded members must be absent before cleanup is complete.");
            return false;
        }
        catch (KsProcgenCleanupBudgetException)
        { issue = new(KsProcgenCleanupBudgetException.IssueCode, "The original search cannot pay for captured cleanup; explicit recovery remains available."); return false; }
        finally { _operations.Exit(this); }
    }

    public int DiscardAll()
    {
        if (_operations.Active) return 0;
        var stages = _ownership.Snapshot(KsProcgenStageKind.Owned).Cast<KsProcgenOwnedStage>().ToArray();
        var pendingCount = _ownership.PendingRetirementSnapshot(KsProcgenStageKind.Owned).Count;
        foreach (var stage in stages)
        {
            try { Discard(stage); }
            catch (Exception exception) { Log.Debug($"Stage disposal failed; captured recovery remains registered: {exception}"); }
        }
        _ownership.DiscardPendingRetirement(KsProcgenStageKind.Owned);
        return stages.Length + pendingCount + DiscardProvisional();
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args) => DiscardAll();

    public override void Shutdown() { DiscardAll(); base.Shutdown(); }

    private static KsProcgenOwnedStageResult Failure(KsProcgenOwnedStageStatus status, string code,
        KsProcgenOwnedInteriorResult? proposal = null, string? message = null) => new(status,
        new(code, message ?? "Complete owned procedural preview could not be retained."), null, proposal);
}
