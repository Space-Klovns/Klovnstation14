using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural.Editor;

public sealed record KsProcgenManagedScene(EntityUid RootUid, MapId MapId, KsProcgenStageKind Kind,
    bool Active, bool Initialized, bool Provisional);

/// <summary>Explicit mapping tools over existing stage/recovery owners; no second scene registry.</summary>
public sealed partial class KsProcgenSceneManagementSystem : EntitySystem
{
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenProvisionalCleanupSystem _provisional = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenOwnedStageSystem _owned = default!;
    [Dependency] private KsProcgenSourceStageSystem _source = default!;
    [Dependency] private KsProcgenHybridStageSystem _hybrid = default!;
    [Dependency] private KsProcgenTileStageSystem _tiles = default!;
    [Dependency] private KsProcgenSurfaceStageSystem _surfaces = default!;
    [Dependency] private KsProcgenContainerStageSystem _containers = default!;
    [Dependency] private KsProcgenAssemblyStageSystem _assemblies = default!;

    private KsProcgenStageHandle[] Stages()
    {
        _ownership.DiscoverLostOwnership();
        return _ownership.Snapshot().Concat(_ownership.PendingRetirementSnapshot()).Distinct().ToArray();
    }

    private IEnumerable<(EntitySystem Owner, KsProcgenStageKind Kind)> Owners()
    {
        yield return (_owned, KsProcgenStageKind.Owned); yield return (_source, KsProcgenStageKind.SourceLayout);
        yield return (_hybrid, KsProcgenStageKind.Hybrid); yield return (_tiles, KsProcgenStageKind.Tiles);
        yield return (_surfaces, KsProcgenStageKind.Surface); yield return (_containers, KsProcgenStageKind.Container);
        yield return (_assemblies, KsProcgenStageKind.Assembly);
    }

    public IReadOnlyList<KsProcgenManagedScene> Snapshot()
    {
        var scenes = Stages().Select(stage => new KsProcgenManagedScene(stage.MapUid, stage.MapId, stage.Kind,
            stage.Active, stage.InitializationPhase == KsProcgenStageInitializationPhase.Initialized, false)).ToList();
        foreach (var (owner, kind) in Owners())
        foreach (var recovery in _provisional.Pending(owner))
            scenes.Add(new(recovery.MapUid, recovery.MapId, kind, false, false, true));
        return Array.AsReadOnly(scenes.OrderBy(scene => (int) scene.MapId).ThenBy(scene => scene.RootUid.ToString(), StringComparer.Ordinal).ToArray());
    }

    public bool Discard(EntityUid rootUid, out KsProcgenIssue? issue)
    {
        issue = null;
        if (_operations.Active) { issue = new("SceneOperationActive", "Wait for the current operation."); return false; }
        var stages = Stages().Where(stage => stage.MapUid == rootUid).ToArray();
        var provisional = Owners().SelectMany(entry => _provisional.Pending(entry.Owner)).Where(entry => entry.MapUid == rootUid).ToArray();
        if (stages.Length + provisional.Length != 1)
        { issue = new("SceneRootUnknownOrAmbiguous", "Select one original captured scene root."); return false; }
        try
        {
            if (provisional.Length != 0) return _provisional.Discard(provisional[0], out issue, chargeSearchWork: false);
            var removed = stages[0] switch
            {
                KsProcgenOwnedStage stage => _owned.Discard(stage, out issue, chargeSearchWork: false),
                KsProcgenSourceStage stage => _source.Discard(stage, out issue, chargeSearchWork: false),
                KsProcgenHybridStage stage => _hybrid.Discard(stage, out issue, chargeSearchWork: false),
                KsProcgenTileStage stage => _tiles.Discard(stage),
                KsProcgenSurfaceStage stage => _surfaces.Discard(stage),
                KsProcgenContainerStage stage => _containers.Discard(stage),
                KsProcgenAssemblyStage stage => _assemblies.Discard(stage),
                _ => false,
            };
            if (!removed) issue ??= new("SceneRetirementUnverified", "Captured cleanup remains registered.");
            return removed;
        }
        catch (Exception exception)
        { Log.Debug($"Scene disposal failed: {exception}"); issue = new("SceneCleanupFailure", "Captured cleanup remains registered."); return false; }
    }

    /// <summary>Retry failed cleanup only; never discard active retained scenes.</summary>
    public int RecoverPending(out KsProcgenIssue? issue)
    {
        issue = null;
        if (_operations.Active) { issue = new("SceneOperationActive", "Wait for the current operation."); return 0; }
        var recovered = _ownership.DiscardPendingRetirement();
        foreach (var (owner, _) in Owners()) recovered += _provisional.DiscardAll(owner);
        return recovered;
    }
}
