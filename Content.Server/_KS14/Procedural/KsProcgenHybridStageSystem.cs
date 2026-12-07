using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.GameTicking;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural;

/// <summary>Prepare both portions before allocating, then retain them under one exact ownership receipt.</summary>
public sealed partial class KsProcgenHybridStageSystem : EntitySystem
{
    [Dependency] private KsProcgenLayoutInstantiationSystem _layouts = default!;
    [Dependency] private KsProcgenOwnedStageSystem _generated = default!;
    [Dependency] private KsProcgenHybridAtmosphereSystem _hybridAtmosphere = default!;
    [Dependency] private KsProcgenHybridElectricalSystem _hybridElectrical = default!;
    [Dependency] private KsProcgenOwnedElectricalSystem _nativeElectrical = default!;
    [Dependency] private KsProcgenRoomInstantiationSystem _rooms = default!;
    [Dependency] private KsProcgenRoomTerrainSystem _terrain = default!;
    [Dependency] private KsProcgenPrototypeManifestSystem _definitions = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenStageLifecycleSystem _lifecycle = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private KsProcgenProvisionalCleanupSystem _provisionalCleanup = default!;
    internal IReadOnlyList<KsProcgenProvisionalCleanup> PendingCleanup => _provisionalCleanup.Pending(this);


    internal bool TryGenerate(KsProcgenProject project, string areaId, KsProcgenRoomMapManifest source,
        KsProcgenRoomEntityExtraction extraction, out KsProcgenHybridStage? stage, out KsProcgenIssue? issue,
        int maximumAllocations = 256, KsProcgenLayoutInstantiationBudgets? sourceBudgets = null,
        KsProcgenOwnedPlanBudgets? planningBudgets = null, KsProcgenOwnedStageBudgets? generatedBudgets = null,
        CancellationToken cancellationToken = default, KsProcgenPackingSearchSession? packingSession = null,
        KsProcgenSourceWorkLedger? sourceWork = null, KsProcgenGeneratedPlanningWork? generatedWork = null,
        KsProcgenHybridResidualChoices? residualChoices = null, bool reusePendingCover = false)
    {
        stage = null; issue = null; sourceBudgets ??= new(); planningBudgets ??= new(); generatedBudgets ??= new();
        if (PendingCleanup.Count != 0 || _generated.PendingCleanup.Count != 0)
            return Reject("HybridProvisionalRecoveryRequired", out issue);
        if (_operations.Active || maximumAllocations is < 2 or > 256 || project == null ||
            !project.TryArea(areaId, out var area) || !area!.RequiresRoomMaps)
            return Reject("InvalidHybridStageInput", out issue);
        maximumAllocations = Math.Min(maximumAllocations, generatedBudgets.MaximumSpawnedEntities);
        if (sourceWork != null) maximumAllocations = Math.Min(maximumAllocations, sourceWork.Remaining(KsProcgenSourceWorkKind.Allocations));
        if (maximumAllocations < 2) return Reject("HybridStageAllocationBudget", out issue);
        if (!_ownership.CanRetain(KsProcgenStageKind.Hybrid)) return Reject("HybridStageRetentionBudget", out issue);
        if (!KsProcgenRequestSnapshot.TryCapture(ProtoMan, area.Request.CopyRequest(), out var request, out issue)) return false;
        if (!_layouts.TryPrepare(project, areaId, source, extraction, maximumAllocations - 2, out var copied, out issue,
                budgets: sourceBudgets, cancellationToken: cancellationToken, packingSession: packingSession, sourceWork: sourceWork, reusePendingSelection: reusePendingCover)) return false;
        if (planningBudgets.AlternativeMaximumRoomCells == null || planningBudgets.AlternativeMaximumRoomCells.Count > 63)
            return Reject("InvalidHybridPlanningBudget", out issue);
        generatedWork ??= new(planningBudgets, generatedBudgets);
        IReadOnlyList<KsProcgenOwnedStageSystem.PreparedScene> residuals;
        KsProcgenHybridElectricalPreparation? electricalPreparation;
        try
        {
            if (!_hybridElectrical.Prepare(area, extraction, out electricalPreparation, out issue, cancellationToken: cancellationToken)) return false;
            if (!PrepareResiduals(area, copied!, generatedWork, maximumAllocations - 2 - copied!.EntityCount, extraction.Definitions,
                    out residuals, out issue, cancellationToken, residualChoices: residualChoices, pendingCover: packingSession?.PendingSelection)) return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Reject("HybridStageCancelled", out issue); }
        catch (Exception exception)
        {
            Log.Debug($"Hybrid residual preparation failed: {exception}");
            return Reject("HybridResidualPreparationFailure", out issue);
        }
        if (copied.TerrainCellCount + residuals.Sum(part => part.TerrainCells) > 65_536)
            return Reject("HybridStageTerrainBudget", out issue);
        if (!_operations.TryEnter(this)) return Reject("HybridStageOperationActive", out issue);
        var allocations = new List<EntityUid>(); var mapId = MapId.Nullspace; var mapUid = EntityUid.Invalid;
        var retained = false;
        try
        {
            _operations.SetSourceWork(this, sourceWork); _operations.SetCapture(this, allocations);
            cancellationToken.ThrowIfCancellationRequested();
            mapUid = _maps.CreateMap(out mapId, runMapInit: false); _maps.SetPaused(mapId, true);
            if (allocations.Count >= maximumAllocations) return Reject("HybridStageAllocationBudget", out issue);
            var grid = _maps.CreateGridEntity(mapId); grid.Comp.CanSplit = false;
            if (!_layouts.TryInstantiatePrepared(copied, grid.Owner, allocations, maximumAllocations,
                    out var layout, out issue, cancellationToken: cancellationToken)) return false;
            var placed = new List<KsProcgenOwnedStageSystem.PlacedScene>();
            foreach (var residual in residuals)
            {
                var failure = residual.Place(_generated, grid.Owner, allocations, maximumAllocations, out var part,
                    cancellationToken: cancellationToken);
                if (failure != null) { issue = failure.Issue; return false; }
                placed.Add(part!);
            }
            KsProcgenHybridElectricalPlacement? electrical = null;
            if (electricalPreparation != null && !_hybridElectrical.Place(electricalPreparation, area, request!, layout!,
                    placed.AsReadOnly(), grid.Owner, allocations, maximumAllocations, generatedWork, out electrical, out issue,
                    cancellationToken: cancellationToken)) return false;
            var candidate = new KsProcgenHybridStage(mapId, mapUid, grid.Owner, allocations, maximumAllocations,
                request!, extraction, layout!, copied.Connectivity, placed.AsReadOnly(), copied.MaximumReferenceReadbackWork, sourceWork, generatedWork, area.Content.Theme.Atmosphere, electrical);
            var failureCode = Inspect(candidate, cancellationToken);
            if (failureCode != null) return Reject(failureCode, out issue);
            cancellationToken.ThrowIfCancellationRequested();
            _ownership.Attach(candidate); retained = true; stage = candidate; return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Reject("HybridStageCancelled", out issue); }
        catch (Exception exception)
        {
            Log.Debug($"Hybrid stage generation failed: {exception}");
            return Reject("HybridStageEngineFailure", out issue);
        }
        finally
        {
            _operations.SetCapture(this, null);
            try
            {
                if (!retained)
                    _provisionalCleanup.RecoverFailed(this, mapId, mapUid, allocations, sourceWork, areaId);
            }
            finally { _operations.Exit(this); }
        }
    }

    internal KsProcgenStageInitializationResult TryInitialize(KsProcgenHybridStage stage,
        CancellationToken cancellationToken = default)
    {
        KsProcgenInitialAtmosphereReceipt? preparedAtmosphere = null;
        KsProcgenInitialElectricalReceipt? preparedElectrical = null;
        var electricalWork = 0;
        string? InspectPower(bool rebuild)
        {
            if (stage.ElectricalPlacement == null) return null;
            var issue = _nativeElectrical.Inspect(ElectricalScene(stage), stage.InitialElectrical ?? preparedElectrical,
                rebuild, stage.GeneratedWork.RemainingElectricalWork, out var receipt, out var used, cancellationToken: cancellationToken,
                captureObservation: stage.InitialElectrical == null);
            electricalWork += used;
            if (!stage.GeneratedWork.SpendElectrical(used)) return "HybridElectricalWorkBudget";
            preparedElectrical = receipt ?? preparedElectrical; return issue;
        }
        var result = _lifecycle.TryInitialize(stage, "HybridStage", afterInitialization =>
        {
            var issue = Inspect(stage, cancellationToken);
            if (issue != null) return issue;
            issue = InspectPower(afterInitialization);
            if (issue != null) return issue;
            issue = _hybridAtmosphere.InitializeOrVerify(stage, afterInitialization, out var receipt);
            preparedAtmosphere = receipt ?? preparedAtmosphere;
            if (issue != null) return issue;
            issue = Inspect(stage, cancellationToken);
            if (issue != null) return issue;
            return afterInitialization ? InspectPower(false) : null;
        }, cancellationToken);
        if (result.Status == KsProcgenStageInitializationStatus.Initialized)
        {
            stage.InitialAtmosphere ??= preparedAtmosphere;
            stage.InitialElectrical ??= preparedElectrical?.WithWork(electricalWork);
        }
        return result;
    }

    internal KsProcgenElectricalScene ElectricalScene(KsProcgenHybridStage stage)
    {
        var electrical = stage.ElectricalPlacement!;
        return new(stage, stage.GridUid, stage.Request, electrical.Scene, electrical.Entities, electrical.Assemblies, electrical.Plan,
            (int maximum, out List<EntityUid> members, out int scanned) => InspectForElectrical(stage, maximum, out members, out scanned))
            { SourceBindings = electrical.Sources };
    }

    // Explicit disposal is a separate recovery operation. Automatic search cleanup supplies
    // the original shared allowance and may not refill it to advance generation.
    internal bool Discard(KsProcgenHybridStage stage) => Discard(stage, out _, chargeSearchWork: false);

    internal bool Discard(KsProcgenHybridStage stage, out KsProcgenIssue? issue, bool chargeSearchWork = true)
    {
        issue = null;
        if (!stage.WasRetained || !_operations.TryEnter(this))
        { issue = new("HybridStageCleanupContext", "Captured stage cleanup is unavailable in the current ownership/operation context."); return false; }
        try
        {
            _operations.SetSourceWork(this, stage.SourceWork);
            _ownership.Release(stage, sourceWork: chargeSearchWork ? stage.SourceWork : null);
            if (_ownership.RetirementIssue(stage, sourceWork: chargeSearchWork ? stage.SourceWork : null) is not { } code) return true;
            issue = new(code, "The captured map and all recorded member identities must be absent before search can advance.");
            return false;
        }
        catch (KsProcgenCleanupBudgetException)
        { issue = new(KsProcgenCleanupBudgetException.IssueCode, "The original search cannot pay for captured cleanup; explicit recovery remains available."); return false; }
        finally { _operations.Exit(this); }
    }

    private void DiscardAll()
    {
        if (_operations.Active) return;
        foreach (var stage in _ownership.Snapshot(KsProcgenStageKind.Hybrid).Cast<KsProcgenHybridStage>())
        {
            try { Discard(stage); }
            catch (Exception exception) { Log.Debug($"Stage disposal failed; captured recovery remains registered: {exception}"); }
        }
        _ownership.DiscardPendingRetirement(KsProcgenStageKind.Hybrid);
        _provisionalCleanup.DiscardAll(this);
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args) => DiscardAll();
    public override void Shutdown() { DiscardAll(); base.Shutdown(); }

    private static bool Reject(string code, out KsProcgenIssue? issue)
    { issue = new(code, "The complete private hybrid scene could not be retained."); return false; }
}
