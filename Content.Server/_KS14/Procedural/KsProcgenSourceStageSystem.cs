using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.GameTicking;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

/// <summary>Selected source portion only; residual cells are not generated or certified.</summary>
internal sealed class KsProcgenSourceStage : KsProcgenStageHandle
{
    internal KsProcgenSourceStage(MapId mapId, EntityUid mapUid, EntityUid gridUid,
        List<EntityUid> allocations, int maximumAllocations, KsProcgenRoomEntityExtraction extraction,
        KsProcgenInstantiatedLayout layout, KsProcgenLayoutConnectivity connectivity, int maximumReferenceWork, KsProcgenSourceWorkLedger? sourceWork)
        : base(mapId, mapUid, KsProcgenStageKind.SourceLayout, allocations, maximumAllocations)
    {
        Connectivity = connectivity; PackingDecision = layout.Packing; SourceWork = sourceWork;
        GridUid = gridUid; Extraction = extraction; Rooms = Array.AsReadOnly(layout.Rooms.ToArray());
        GeneratedCells = Array.AsReadOnly(layout.GeneratedCells.ToArray());
        MaximumReferenceWork = maximumReferenceWork; ReferenceWorkUsed = layout.ReferenceReadbackWork;
        // The mutable packing result is diagnostic output, never retained write/audit authority.
        ExpectedMembers = Rooms.SelectMany(room => room.Instance.Members.Values).Append(mapUid).Append(gridUid).ToHashSet();
        TerrainCellCount = Rooms.Sum(room => room.Instance.Terrain.Tiles.Count);
    }

    internal EntityUid GridUid { get; }
    internal KsProcgenLayoutConnectivity Connectivity { get; }
    internal KsProcgenSourceWorkLedger? SourceWork { get; }
    // Decision identity only; all routing/write authority stays in the frozen Connectivity receipt.
    internal KsProcgenPackingResult PackingDecision { get; }
    internal KsProcgenRoomEntityExtraction Extraction { get; }
    internal IReadOnlyList<KsProcgenSelectedRoomInstance> Rooms { get; }
    internal IReadOnlyList<Vector2i> GeneratedCells { get; }
    internal int ReferenceWorkUsed { get; private set; }
    internal int MaximumReferenceWork { get; }
    internal int TerrainCellCount { get; }
    private HashSet<EntityUid> ExpectedMembers { get; }
    internal bool HasExactMembers(IEnumerable<EntityUid> members) => ExpectedMembers.SetEquals(members);
    internal bool HasMember(EntityUid uid) => ExpectedMembers.Contains(uid);
    internal void ChargeReferenceWork(int used) => ReferenceWorkUsed += used;
}

/// <summary>
/// Retains a private source layout through the common paused initialization transaction.
/// This internal foundation does not authorize hybrid generation, activation or publication.
/// </summary>
public sealed partial class KsProcgenSourceStageSystem : EntitySystem
{
    [Dependency] private KsProcgenLayoutInstantiationSystem _layouts = default!;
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
        KsProcgenRoomEntityExtraction extraction, out KsProcgenSourceStage? stage, out KsProcgenIssue? issue,
        int maximumAllocations = 256, KsProcgenLayoutInstantiationBudgets? budgets = null,
        CancellationToken cancellationToken = default, KsProcgenPackingSearchSession? packingSession = null,
        KsProcgenSourceWorkLedger? sourceWork = null)
    {
        stage = null; issue = null;
        if (PendingCleanup.Count != 0) return Reject("SourceProvisionalRecoveryRequired", out issue);
        if (_operations.Active || maximumAllocations is < 2 or > KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage)
            return Reject("SourceStageInput", out issue);
        if (sourceWork != null)
        {
            maximumAllocations = Math.Min(maximumAllocations, sourceWork.Remaining(KsProcgenSourceWorkKind.Allocations));
            if (maximumAllocations < 2) return Reject("SourceStageSpawnBudget", out issue);
        }
        if (cancellationToken.IsCancellationRequested) return Reject("SourceStageCancelled", out issue);
        if (!_ownership.CanRetain(KsProcgenStageKind.SourceLayout)) return Reject("SourceStageRetentionBudget", out issue);
        if (!_layouts.TryPrepare(project, areaId, source, extraction, maximumAllocations - 2,
                out var plan, out issue, budgets: budgets, cancellationToken: cancellationToken, packingSession: packingSession, sourceWork: sourceWork)) return false;
        if (!_operations.TryEnter(this)) return Reject("SourceStageOperationActive", out issue);
        var allocations = new List<EntityUid>(); var mapId = MapId.Nullspace; var mapUid = EntityUid.Invalid;
        var retained = false;
        try
        {
            _operations.SetSourceWork(this, sourceWork);
            _operations.SetCapture(this, allocations);
            cancellationToken.ThrowIfCancellationRequested();
            mapUid = _maps.CreateMap(out mapId, runMapInit: false);
            _maps.SetPaused(mapId, true);
            if (allocations.Count >= maximumAllocations) return Reject("SourceStageSpawnBudget", out issue);
            var grid = _maps.CreateGridEntity(mapId); grid.Comp.CanSplit = false;
            if (!_layouts.TryInstantiatePrepared(plan!, grid.Owner, allocations, maximumAllocations,
                    out var layout, out issue, cancellationToken: cancellationToken)) return false;
            var candidate = new KsProcgenSourceStage(mapId, mapUid, grid.Owner, allocations, maximumAllocations,
                extraction, layout!, plan!.Connectivity, plan.MaximumReferenceReadbackWork, sourceWork);
            var work = NewWork(candidate, cancellationToken);
            string? failure;
            try { failure = Inspect(candidate, work, cancellationToken); }
            finally { candidate.ChargeReferenceWork(work.Used); }
            if (failure != null) return Reject(failure, out issue);
            cancellationToken.ThrowIfCancellationRequested();
            _ownership.Attach(candidate);
            stage = candidate; retained = true; return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Reject("SourceStageCancelled", out issue); }
        catch (Exception exception)
        {
            Log.Debug($"Source layout staging failed: {exception}");
            return Reject("SourceStageEngineFailure", out issue);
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

    internal KsProcgenStageInitializationResult TryInitialize(KsProcgenSourceStage stage,
        CancellationToken cancellationToken = default)
    {
        var work = NewWork(stage, cancellationToken);
        try
        {
            var result = _lifecycle.TryInitialize(stage, "SourceStage", _ => Inspect(stage, work, cancellationToken), cancellationToken);
            return result.Status == KsProcgenStageInitializationStatus.Rejected &&
                result.IssueCode?.EndsWith("Budget", StringComparison.Ordinal) == true
                ? new(KsProcgenStageInitializationStatus.BudgetExceeded, result.IssueCode) : result;
        }
        finally { stage.ChargeReferenceWork(work.Used); }
    }

    private static KsProcgenReferenceReadbackWork NewWork(KsProcgenSourceStage stage, CancellationToken cancellationToken) =>
        new(maximum: Math.Max(0, stage.MaximumReferenceWork - stage.ReferenceWorkUsed), cancellationToken: cancellationToken,
            sourceWork: stage.SourceWork);

    private string? Inspect(KsProcgenSourceStage stage, KsProcgenReferenceReadbackWork work, CancellationToken cancellationToken)
        => Inspect(stage, work, cancellationToken, stage.MaxSpawnedEntities, out _, out _);

    /// <summary>Fresh read-only observation with its own allowance; never spends the initialization receipt.</summary>
    internal string? InspectScene(KsProcgenSourceStage stage, int maximumScannedEntities, int maximumReferenceWork,
        out List<EntityUid> members, out int scannedEntities, out int referenceWorkUsed)
    {
        members = new(); scannedEntities = 0; referenceWorkUsed = 0;
        if (stage == null || !_ownership.Owns(stage) || stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized)
            return "InvalidInitializedSourceScene";
        if (maximumScannedEntities is < 1 or > 131_072 || maximumReferenceWork is < 0 or > 4_194_304)
            return "InvalidSourceSceneBudget";
        var work = new KsProcgenReferenceReadbackWork(maximum: maximumReferenceWork, sourceWork: stage.SourceWork);
        try { return Inspect(stage, work, CancellationToken.None, maximumScannedEntities, out members, out scannedEntities); }
        finally { referenceWorkUsed = work.Used; }
    }

    private string? Inspect(KsProcgenSourceStage stage, KsProcgenReferenceReadbackWork work, CancellationToken cancellationToken,
        int maximumScannedEntities, out List<EntityUid> members, out int scannedEntities)
    {
        members = new(); scannedEntities = 0;
        cancellationToken.ThrowIfCancellationRequested();
        var initialized = stage.InitializationPhase == KsProcgenStageInitializationPhase.Initialized;
        if (!stage.Active) return "SourceStageRetired";
        if (stage.SourceWork?.AllocationOverrun == true) return "SourceStageCumulativeSpawnBudget";
        if (stage.SpawnedEntityCount > stage.MaxSpawnedEntities) return "SourceStageSpawnBudget";
        if (!_maps.TryGetMap(stage.MapId, out var actualMapUid) || actualMapUid != stage.MapUid || Terminating(stage.MapUid) ||
            EntityManager.IsQueuedForDeletion(stage.MapUid) || !_maps.IsPaused(stage.MapId) ||
            !TryComp(stage.MapUid, out MapComponent? map) || !map.MapPaused ||
            _maps.IsInitialized(stage.MapId) != initialized ||
            Transform(stage.MapUid).LocalPosition != Vector2.Zero || Transform(stage.MapUid).LocalRotation != Angle.Zero)
            return "SourceStageMapDrift";
        if (!TryComp(stage.GridUid, out MapGridComponent? grid) || grid.CanSplit || grid.TileSize != 1 ||
            Terminating(stage.GridUid) || EntityManager.IsQueuedForDeletion(stage.GridUid) ||
            !TryComp(stage.GridUid, out TransformComponent? frame) || frame.ParentUid != stage.MapUid ||
            frame.MapUid != stage.MapUid || frame.MapID != stage.MapId || frame.LocalPosition != Vector2.Zero || frame.LocalRotation != Angle.Zero ||
            _maps.GetFilledTileCount((stage.GridUid, grid)) != stage.TerrainCellCount)
            return "SourceStageFrameDrift";
        if (!_definitions.Matches(stage.Extraction.Definitions, out var issue)) return issue!.Code;
        var membershipIssue = _ownership.InspectMapMembers(stage, Math.Min(stage.MaxSpawnedEntities, maximumScannedEntities),
            "SourceStage", out members, out scannedEntities, sourceWork: stage.SourceWork);
        if (membershipIssue != null) return membershipIssue;
        if (!stage.HasExactMembers(members)) return "SourceStageMemberDrift";
        foreach (var uid in stage.SpawnedEntities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Exists(uid) && (!stage.HasMember(uid) || EntityManager.IsQueuedForDeletion(uid) ||
                !TryComp(uid, out MetaDataComponent? metadata) || !metadata.EntityPaused || metadata.EntityLifeStage !=
                (initialized ? EntityLifeStage.MapInitialized : EntityLifeStage.Initialized))) return "SourceStageMemberDrift";
        }
        foreach (var room in stage.Rooms)
        {
            if (!_terrain.VerifyTiles(room.Instance.Terrain, (stage.GridUid, grid), out issue, cancellationToken: cancellationToken) ||
                !_rooms.VerifyGraph(stage.Extraction, room.AssetId, stage.GridUid, room.Instance.Origin, room.Instance.QuarterTurns,
                    room.Instance.Members, out issue, cancellationToken: cancellationToken,
                    afterMapInitialization: initialized, referenceWork: work)) return issue!.Code;
        }
        return _layouts.InspectHullCorners((stage.GridUid, grid), stage.Rooms, members, stage.SourceWork,
                cancellationToken, unbuiltResidual: stage.GeneratedCells) ??
            _layouts.InspectPinnedBoundaries(stage.MapUid, (stage.GridUid, grid), stage.Rooms, members, stage.Connectivity,
            stage.SourceWork, cancellationToken, unbuiltResidual: stage.GeneratedCells);
    }

    // Explicit disposal is a separate recovery operation. Automatic search cleanup supplies
    // the original shared allowance and may not refill it to advance generation.
    internal bool Discard(KsProcgenSourceStage stage) => Discard(stage, out _, chargeSearchWork: false);

    internal bool Discard(KsProcgenSourceStage stage, out KsProcgenIssue? issue, bool chargeSearchWork = true)
    {
        issue = null;
        if (!stage.WasRetained || !_operations.TryEnter(this))
        { issue = new("SourceStageCleanupContext", "Captured stage cleanup is unavailable in the current ownership/operation context."); return false; }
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
        foreach (var stage in _ownership.Snapshot(KsProcgenStageKind.SourceLayout).Cast<KsProcgenSourceStage>())
        {
            try { Discard(stage); }
            catch (Exception exception) { Log.Debug($"Stage disposal failed; captured recovery remains registered: {exception}"); }
        }
        _ownership.DiscardPendingRetirement(KsProcgenStageKind.SourceLayout);
        _provisionalCleanup.DiscardAll(this);
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args) => DiscardAll();
    public override void Shutdown() { DiscardAll(); base.Shutdown(); }

    private static bool Reject(string code, out KsProcgenIssue? issue)
    { issue = new(code, "The owned source portion could not be retained; residual cells remain ungenerated."); return false; }
}
