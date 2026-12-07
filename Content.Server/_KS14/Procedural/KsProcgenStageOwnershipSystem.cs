using System.Linq;
using Content.Shared.GameTicking;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Procedural;

public enum KsProcgenStageKind : byte { Tiles, Surface, Container, Assembly, Owned, SourceLayout, Hybrid }

public enum KsProcgenStageInitializationPhase : byte { Uninitialized, Initializing, Initialized }
public enum KsProcgenStageLifecyclePhase : byte { Uninitialized, Initializing, Initialized, Retired }

/// <summary>Common stage data, retained authoritatively by its map's ownership component.</summary>
public abstract class KsProcgenStageHandle
{
    private protected KsProcgenStageHandle(MapId mapId, EntityUid mapUid, KsProcgenStageKind kind,
        List<EntityUid> spawnedEntities, int maxSpawnedEntities)
    {
        MapId = mapId; MapUid = mapUid; Kind = kind; SpawnedEntities = spawnedEntities; MaxSpawnedEntities = maxSpawnedEntities;
    }
    public MapId MapId { get; }
    public EntityUid MapUid { get; }
    public KsProcgenStageKind Kind { get; }
    public bool Active { get; internal set; } = true;
    public KsProcgenStageInitializationPhase InitializationPhase { get; internal set; }
    public KsProcgenStageLifecyclePhase LifecyclePhase => !Active ? KsProcgenStageLifecyclePhase.Retired :
        InitializationPhase switch
        {
            KsProcgenStageInitializationPhase.Initializing => KsProcgenStageLifecyclePhase.Initializing,
            KsProcgenStageInitializationPhase.Initialized => KsProcgenStageLifecyclePhase.Initialized,
            _ => KsProcgenStageLifecyclePhase.Uninitialized,
        };
    /// <summary>Cumulative recorded allocations, including subsequently deleted initializer entities.</summary>
    public int SpawnedEntityCount => SpawnedEntities.Count;
    public int MaxSpawnedEntities { get; }
    internal bool WasRetained;
    internal List<EntityUid> SpawnedEntities { get; }
}

/// <summary>Server-only volatile ownership. No stage object or entity references are serialized.</summary>
[RegisterComponent]
public sealed partial class KsProcgenStageSessionComponent : Component
{
    public KsProcgenStageHandle? Stage { get; internal set; }
}

/// <summary>
/// One authoritative map/component registry and cleanup path for all preview kinds. This does not
/// establish network/atmos/power activation isolation, publication permission or operational proof.
/// </summary>
public sealed partial class KsProcgenStageOwnershipSystem : EntitySystem
{
    public const int MaximumRetainedPerKind = 16;
    public const int MaximumRetainedStages = 64;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    // Map components disappear during retirement; keep captured handles before clearing them.
    // SpawnedEntities remains the original recorder, including late initializer allocations.
    private readonly HashSet<KsProcgenStageHandle> _pendingRetirement = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsProcgenStageSessionComponent, ComponentShutdown>(OnSessionShutdown);
        SubscribeLocalEvent<KsProcgenStageSessionComponent, EntityTerminatingEvent>(OnSessionTerminating);
        SubscribeLocalEvent<KsProcgenStageRecoveryComponent, ComponentShutdown>(OnRecoveryShutdown);
        SubscribeLocalEvent<KsProcgenStageRecoveryComponent, EntityTerminatingEvent>(OnRecoveryTerminating);
    }

    public int RetainedStageCount => Snapshot().Count;
    public int Count(KsProcgenStageKind kind) => Snapshot(kind).Count;

    internal bool CanRetain(KsProcgenStageKind kind)
    {
        DiscoverLostOwnership();
        return !_pendingRetirement.Any(stage => stage.Kind == kind) &&
            Count(kind) < MaximumRetainedPerKind &&
            (long) RetainedStageCount + _pendingRetirement.Count < MaximumRetainedStages;
    }

    internal IReadOnlyList<KsProcgenStageHandle> PendingRetirementSnapshot(KsProcgenStageKind? kind = null) =>
        Array.AsReadOnly(_pendingRetirement.Where(stage => kind == null || stage.Kind == kind).ToArray());

    /// <summary>Read-only, bounded audit; IsPaused alone also accepts uninitialized maps.</summary>
    internal string? PauseIssue(KsProcgenStageHandle stage, string prefix)
    {
        if (stage.MaxSpawnedEntities is < 1 or > KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage ||
            stage.SpawnedEntityCount > stage.MaxSpawnedEntities) return prefix + "SpawnBudget";
        if (MapPauseIssue(stage, prefix) is { } mapIssue) return mapIssue;
        foreach (var uid in stage.SpawnedEntities)
        {
            // Deleted temporary allocations still count against the cumulative allowance.
            if (!Exists(uid)) continue;
            if (!TryComp(uid, out MetaDataComponent? metadataComponent) || !metadataComponent.EntityPaused)
                return prefix + "MemberPauseDrift";
        }
        return null;
    }

    internal string? MapPauseIssue(KsProcgenStageHandle stage, string prefix)
    {
        if (!_maps.TryGetMap(stage.MapId, out var actualMapUid) || actualMapUid != stage.MapUid ||
            !TryComp(stage.MapUid, out MapComponent? mapComponent) || !mapComponent.MapPaused)
            return prefix + "MapPauseDrift";
        return null;
    }

    /// <summary>Complete map transform tree, including contained and paused members; bounded before enqueue.</summary>
    internal string? InspectMapMembers(KsProcgenStageHandle stage, int maximumEntities, string prefix,
        out List<EntityUid> members, out int scannedEntities, KsProcgenSourceWorkLedger? sourceWork = null) =>
        InspectMapMembers(stage.MapUid, stage.SpawnedEntities, maximumEntities, prefix, out members, out scannedEntities, sourceWork);

    internal string? InspectMapMembers(EntityUid mapUid, IReadOnlyCollection<EntityUid> allocations, int maximumEntities,
        string prefix, out List<EntityUid> members, out int scannedEntities, KsProcgenSourceWorkLedger? sourceWork = null,
        Func<EntityUid, TransformComponent, bool>? admitTransientLeaf = null)
    {
        members = new();
        scannedEntities = 0;
        if (sourceWork != null) maximumEntities = Math.Min(maximumEntities, sourceWork.Remaining(KsProcgenSourceWorkKind.SceneScans));
        var owned = allocations.ToHashSet();
        var pending = new Stack<(EntityUid Uid, EntityUid Parent)>();
        var visited = new HashSet<EntityUid>();
        pending.Push((mapUid, EntityUid.Invalid));
        while (pending.TryPop(out var entry))
        {
            if (scannedEntities >= maximumEntities || sourceWork?.Spend(KsProcgenSourceWorkKind.SceneScans) == false)
                return prefix + "EntityScanBudget";
            scannedEntities++;
            if (!visited.Add(entry.Uid) || !TryComp(entry.Uid, out TransformComponent? transform) ||
                entry.Uid != mapUid && (transform.MapUid != mapUid || transform.ParentUid != entry.Parent))
                return prefix + "SceneMembershipDrift";
            if (!owned.Contains(entry.Uid))
            {
                if (transform.ChildCount != 0 || admitTransientLeaf?.Invoke(entry.Uid, transform) != true)
                    return prefix + "SceneForeignEntity";
                continue;
            }
            members.Add(entry.Uid);
            using var children = transform.ChildEnumerator;
            while (children.MoveNext(out var childUid))
            {
                if (pending.Count >= maximumEntities - scannedEntities) return prefix + "EntityScanBudget";
                pending.Push((childUid, entry.Uid));
            }
        }
        return null;
    }

    public IReadOnlyList<KsProcgenStageHandle> Snapshot(KsProcgenStageKind? kind = null)
    {
        var stages = new List<KsProcgenStageHandle>();
        // Ordinary queries omit paused entities. Every preview here is deliberately paused.
        var query = AllEntityQuery<KsProcgenStageSessionComponent>();
        while (query.MoveNext(out var mapUid, out var session))
            if (session.Stage is { Active: true } stage && stage.MapUid == mapUid &&
                (kind == null || stage.Kind == kind) && Owns(stage)) stages.Add(stage);
        return stages.ToArray();
    }

    internal bool Owns(KsProcgenStageHandle? stage) => stage is { Active: true } &&
        TryComp<KsProcgenStageSessionComponent>(stage.MapUid, out var session) && ReferenceEquals(session.Stage, stage) &&
        TryComp<KsProcgenStageRecoveryComponent>(stage.MapUid, out var recovery) && ReferenceEquals(recovery.Stage, stage) &&
        _maps.TryGetMap(stage.MapId, out var actualMap) && actualMap == stage.MapUid && !Terminating(stage.MapUid) &&
        !EntityManager.IsQueuedForDeletion(stage.MapUid);

    internal void Attach(KsProcgenStageHandle stage)
    {
        if (!stage.Active || stage.WasRetained || PauseIssue(stage, "Stage") != null || !CanRetain(stage.Kind) ||
            !_maps.TryGetMap(stage.MapId, out var mapUid) || mapUid != stage.MapUid || Terminating(stage.MapUid) || EntityManager.IsQueuedForDeletion(stage.MapUid))
            throw new InvalidOperationException("The preview cannot acquire map ownership.");
        var session = EnsureComp<KsProcgenStageSessionComponent>(stage.MapUid);
        var recovery = EnsureComp<KsProcgenStageRecoveryComponent>(stage.MapUid);
        if (recovery.Stage != null || !TryComp<KsProcgenStageRecoveryComponent>(stage.MapUid, out var capturedRecovery) ||
            !ReferenceEquals(recovery, capturedRecovery) || session.Stage != null || !TryComp<KsProcgenStageSessionComponent>(stage.MapUid, out var attached) || !ReferenceEquals(session, attached) ||
            Terminating(stage.MapUid) || EntityManager.IsQueuedForDeletion(stage.MapUid) || PauseIssue(stage, "Stage") != null)
            throw new InvalidOperationException("The preview map is already owned or invalidated.");
        session.Stage = stage;
        recovery.Stage = stage;
        stage.WasRetained = true;
        _recoveryMaps.Add(stage.MapUid);
    }

    /// <summary>Observe actual retirement before search advances; Active alone is not a cleanup receipt.</summary>
    internal string? RetirementIssue(KsProcgenStageHandle stage, KsProcgenSourceWorkLedger? sourceWork = null)
    {
        if (stage.Active || !stage.WasRetained) return "StageRetirementNotRetired";
        if (ReplacementOwnerIssue(stage) is { } ownershipIssue) return ownershipIssue;
        var issue = AllocationRetirementIssue(stage.MapId, stage.MapUid, stage.SpawnedEntities, sourceWork: sourceWork);
        if (issue == null) _pendingRetirement.Remove(stage);
        return issue;
    }

    /// <summary>Observe captured allocation identities, including transactions which never acquired retention.</summary>
    internal string? AllocationRetirementIssue(MapId mapId, EntityUid mapUid, IReadOnlyList<EntityUid> allocations,
        KsProcgenSourceWorkLedger? sourceWork = null)
    {
        if (sourceWork?.Spend(KsProcgenSourceWorkKind.SceneScans) == false) return "StageRetirementObservationBudget";
        var mapped = _maps.TryGetMap(mapId, out var actualMapUid);
        if (mapUid.IsValid() && (Exists(mapUid) || mapped && actualMapUid == mapUid)) return "StageRetirementMapRemaining";
        var capturedMapBinding = false;
        foreach (var uid in allocations)
        {
            if (sourceWork?.Spend(KsProcgenSourceWorkKind.SceneScans) == false) return "StageRetirementObservationBudget";
            if (Exists(uid)) return "StageRetirementMemberRemaining";
            capturedMapBinding |= mapped && actualMapUid == uid;
        }
        if (capturedMapBinding) return "StageRetirementMapRemaining";
        // A failed CreateMap may not have returned its UID. Never infer deletion authority over
        // another map just from an ID; retain ambiguous recovery instead of deleting that map.
        if (!mapUid.IsValid() && mapped) return "StageRetirementMapIdentityUnknown";
        return null;
    }

    internal string? AllocationCleanupContextIssue(EntityUid mapUid) =>
        TryComp<KsProcgenStageSessionComponent>(mapUid, out var session) && session.Stage != null ||
        TryComp<KsProcgenStageRecoveryComponent>(mapUid, out var recovery) && recovery.Stage != null
            ? "StageRetirementOwnershipConflict" : null;

    private static KsProcgenSourceWorkLedger? NativeWork(KsProcgenStageHandle stage) => stage switch
    {
        KsProcgenOwnedStage generated => generated.NativeWork,
        KsProcgenSourceStage source => source.SourceWork,
        KsProcgenHybridStage hybrid => hybrid.SourceWork,
        _ => null,
    };

    private string? ReplacementOwnerIssue(KsProcgenStageHandle stage) =>
        TryComp<KsProcgenStageSessionComponent>(stage.MapUid, out var session) &&
        session.Stage != null && !ReferenceEquals(session.Stage, stage) ||
        TryComp<KsProcgenStageRecoveryComponent>(stage.MapUid, out var recovery) &&
        recovery.Stage != null && !ReferenceEquals(recovery.Stage, stage)
            ? "StageRetirementOwnershipConflict" : null;

    /// <summary>Keep a genuinely retained handle when a caller discovers lost component/map ownership.</summary>
    internal void RegisterOwnershipLoss(KsProcgenStageHandle? stage)
    {
        if (stage == null || !stage.WasRetained || Owns(stage)) return;
        _pendingRetirement.Add(stage);
        stage.Active = false;
    }

    /// <summary>Retired handles can finish cleaning late initialization allocations, never a reused map ID.</summary>
    internal bool Release(KsProcgenStageHandle? stage, KsProcgenSourceWorkLedger? sourceWork = null)
    {
        if (stage == null || !stage.WasRetained) return false;
        var owned = Owns(stage);
        _pendingRetirement.Add(stage);
        stage.Active = false;
        if (ReplacementOwnerIssue(stage) != null) return false;
        if (TryComp<KsProcgenStageSessionComponent>(stage.MapUid, out var session) && ReferenceEquals(session.Stage, stage)) session.Stage = null;
        Cleanup(stage.MapId, stage.MapUid, stage.SpawnedEntities, sourceWork: sourceWork);
        // A stage created outside native search can finish retirement here. Search-owned stages
        // retain their explicit, charged retirement check before the search advances.
        if (NativeWork(stage) == null)
            RetirementIssue(stage);
        return owned;
    }

    internal void Cleanup(MapId mapId, EntityUid mapUid, IReadOnlyList<EntityUid> entities,
        bool deleteMap = true, KsProcgenSourceWorkLedger? sourceWork = null)
    {
        var capturedCount = entities.Count;
        if (sourceWork != null && ((long) capturedCount + 1 > int.MaxValue ||
                !sourceWork.Spend(KsProcgenSourceWorkKind.CleanupSteps, amount: capturedCount + 1)))
            throw new KsProcgenCleanupBudgetException();
        // The recorder only appends. Avoid an unmetered Reverse/ToArray copy, and do not let a
        // deletion callback extend this pass indefinitely. Late captured UIDs remain on its receipt.
        for (var index = capturedCount - 1; index >= 0; index--)
        {
            var uid = entities[index];
            if (uid != mapUid && Exists(uid) && !Terminating(uid)) Del(uid);
        }
        if (deleteMap && _maps.TryGetMap(mapId, out var actualMap) && actualMap == mapUid && !Terminating(mapUid)) _maps.DeleteMap(mapId);
    }

    private void OnSessionShutdown(Entity<KsProcgenStageSessionComponent> entity, ref ComponentShutdown args)
        => Retire(entity);

    private void OnSessionTerminating(Entity<KsProcgenStageSessionComponent> entity, ref EntityTerminatingEvent args)
        => Retire(entity);

    private void Retire(Entity<KsProcgenStageSessionComponent> entity)
    {
        if (entity.Comp.Stage is not { } stage) return;
        if (!stage.WasRetained || stage.MapUid != entity.Owner) { entity.Comp.Stage = null; return; }
        _pendingRetirement.Add(stage);
        entity.Comp.Stage = null;
        stage.Active = false;
        if (ReplacementOwnerIssue(stage) != null) return;
        // An external deletion may occur outside any preview operation. Prevent cleanup callbacks
        // from nesting another preview, while permitting cleanup inside an already active operation.
        var entered = _operations.TryEnter(this);
        try
        {
            try { Cleanup(stage.MapId, stage.MapUid, stage.SpawnedEntities, deleteMap: false, sourceWork: NativeWork(stage)); }
            catch (KsProcgenCleanupBudgetException)
            {
                Log.Debug("Automatic stage retirement exhausted its original cleanup allowance; the captured handle remains registered.");
                return;
            }
            if (Exists(stage.MapUid) && !Terminating(stage.MapUid)) QueueDel(stage.MapUid);
        }
        finally { if (entered) _operations.Exit(this); }
    }

    /// <summary>Explicit recovery of inactive retained handles, independent of a caller keeping its result.</summary>
    internal int DiscardPendingRetirement(KsProcgenStageKind? kind = null)
    {
        if (!_operations.TryEnter(this)) return 0;
        var count = 0;
        try
        {
            DiscoverLostOwnership();
            foreach (var stage in PendingRetirementSnapshot(kind))
            {
                try
                {
                    var sourceWork = stage switch
                    {
                        KsProcgenOwnedStage generated => generated.NativeWork,
                        KsProcgenSourceStage source => source.SourceWork,
                        KsProcgenHybridStage hybrid => hybrid.SourceWork,
                        _ => null,
                    };
                    _operations.SetSourceWork(this, sourceWork);
                    if (ReplacementOwnerIssue(stage) != null) continue;
                    Cleanup(stage.MapId, stage.MapUid, stage.SpawnedEntities);
                    if (RetirementIssue(stage) == null) count++;
                }
                catch (Exception exception)
                {
                    Log.Debug($"Retained stage recovery failed: {exception}");
                    // Keep the original handle for subsequent explicit recovery.
                }
            }
        }
        finally { _operations.Exit(this); }
        return count;
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args) => DiscardPendingRetirement();

    public override void Shutdown()
    {
        DiscardPendingRetirement();
        base.Shutdown();
    }

}
