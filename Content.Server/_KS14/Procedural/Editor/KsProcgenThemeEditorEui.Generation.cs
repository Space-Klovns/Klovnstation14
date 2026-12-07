using System.Linq;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorEui
{
    private const int MaximumSceneOperations = 64;
    private const int MaximumSceneGenerations = 8;
    private readonly Dictionary<Guid, (string Status, string Detail)> _sceneReceipts = new();
    private Guid _sceneAcknowledgedOperation;
    private string _sceneStatus = "ks-procgen-theme-scene-ready";
    private string _sceneDetail = string.Empty;
    private string _sceneCleanupIssue = string.Empty;
    private string _sceneSearchStatus = string.Empty;
    private KsProcgenThemeSceneAttempt[] _sceneAttempts = [];
    private KsProcgenHostedEditorGasReport? _sceneAtmosphere;
    private EntityUid? _sceneRoot;
    private string _sceneMap = string.Empty;
    private string _sceneGrid = string.Empty;
    private int _sceneRevision = -1;
    private int _sceneGenerations;
    private bool _sceneEditorClosed;
    private KsProcgenSavedThemeJob? _sceneJob;
    private Guid _sceneGenerationOperation;

    private void ReconcileScene()
    {
        if (_sceneRoot is not { } rootUid ||
            _entities.System<KsProcgenSceneManagementSystem>().Snapshot().Any(scene => scene.RootUid == rootUid)) return;
        _sceneRoot = null;
        _sceneMap = _sceneGrid = string.Empty;
        _sceneRevision = -1;
        _sceneCleanupIssue = string.Empty;
    }

    private KsProcgenThemeSceneState CaptureSceneState()
    {
        ReconcileScene();
        return new()
        {
            AcknowledgedOperation = _sceneAcknowledgedOperation, Status = _sceneStatus, Detail = _sceneDetail,
            ProjectKey = _sceneProjectKey, CanSaveProject = _savedRevision == _revision && _savedKey.Length != 0 &&
                _sceneRoot == null && _sceneJob == null && _sceneProjectSaves < 8 && _sceneReceipts.Count < MaximumSceneOperations,
            HasScene = _sceneRoot != null, Revision = _sceneRevision, Map = _sceneMap,
            Root = _sceneRoot?.ToString() ?? string.Empty, Grid = _sceneGrid,
            SearchStatus = _sceneSearchStatus, Attempts = _sceneAttempts.ToArray(), CleanupIssueCode = _sceneCleanupIssue,
            JobActive = _sceneJob != null, JobPhase = _sceneJob?.Phase ?? KsProcgenThemeJobPhase.Idle,
            CancellationRequested = _sceneJob?.Cancellation.IsCancellationRequested == true, Atmosphere = _sceneAtmosphere,
            CanGenerate = _savedRevision == _revision && _savedKey.Length != 0 && _sceneRoot == null && _sceneJob == null &&
                _sceneGenerations < MaximumSceneGenerations && _sceneReceipts.Count < MaximumSceneOperations,
        };
    }

    // Called only after the EUI's per-message Mapping permission check. Generation always uses
    // the server's saved key and captured root; message fields never choose native entity handles.
    private void HandleSceneRequest(KsProcgenThemeSceneRequest request)
    {
        if (_sceneEditorClosed) return;
        _sceneAcknowledgedOperation = request.OperationId;
        if (request.DocumentId != _documentId || request.OperationId == Guid.Empty)
        { _sceneStatus = "ks-procgen-theme-scene-error"; _sceneDetail = "SceneDocumentMismatch"; StateDirty(); return; }
        if (_sceneReceipts.TryGetValue(request.OperationId, out var receipt))
        { _sceneStatus = receipt.Status; _sceneDetail = receipt.Detail; StateDirty(); return; }
        if (_sceneReceipts.Count >= MaximumSceneOperations && request.Action is KsProcgenThemeSceneAction.Generate or KsProcgenThemeSceneAction.ValidateConnections or KsProcgenThemeSceneAction.SaveProject)
        { _sceneStatus = "ks-procgen-theme-scene-error"; _sceneDetail = "SceneSessionOperationLimit"; StateDirty(); return; }
        if (_sceneJob != null && request.Action != KsProcgenThemeSceneAction.Cancel)
        { _sceneStatus = "ks-procgen-theme-scene-error"; _sceneDetail = "SceneJobActive"; StateDirty(); return; }
        _sceneDetail = string.Empty;
        if (request.ExpectedRevision != _revision)
        { _sceneStatus = "ks-procgen-theme-scene-error"; _sceneDetail = "SceneRevisionConflict"; }
        else if (request.Action == KsProcgenThemeSceneAction.Discard)
            DiscardEditorScene();
        else if (request.Action == KsProcgenThemeSceneAction.Generate)
            GenerateEditorScene(request);
        else if (request.Action == KsProcgenThemeSceneAction.SaveProject)
            SaveEditorProject(request);
        else if (request.Action == KsProcgenThemeSceneAction.ValidateConnections)
            ValidateEditorConnections(request);
        else if (request.Action == KsProcgenThemeSceneAction.Cancel)
        {
            var cancelled = _sceneJob != null && _entities.System<KsProcgenSavedThemeJobSystem>().Cancel(this, _sceneJob);
            _sceneStatus = cancelled ? "ks-procgen-theme-scene-cancelling" : "ks-procgen-theme-scene-error";
            _sceneDetail = cancelled ? string.Empty : "NoActiveSceneJob";
        }
        else
        { _sceneStatus = "ks-procgen-theme-scene-error"; _sceneDetail = "UnsupportedSceneAction"; }
        // Once the receipt cap is full, no later generation can start. Cleanup/cancel remain
        // usable; repeating them cannot affect a future scene in this exhausted session.
        if (_sceneReceipts.Count < MaximumSceneOperations)
            _sceneReceipts.Add(request.OperationId, (_sceneStatus, _sceneDetail));
        if (_sceneEditorClosed) DiscardEditorScene();
        else StateDirty();
    }

    private void ValidateEditorConnections(KsProcgenThemeSceneRequest request)
    {
        _sceneStatus = "ks-procgen-theme-scene-error";
        if (!KsProcgenThemeSceneShape.TryBuild(request, out var shape, out var issue) || request.Connections == null ||
            !request.Connections.TryBuild(out var domain, out issue))
        { _sceneDetail = issue?.Code ?? "InvalidSceneConnections"; return; }
        if (domain == null) { _sceneDetail = "SceneConnectionsNotEnabled"; return; }
        if (!KsProcgenGeometry.TryNormalize(new()
        {
            RequestId = "SavedThemeRoom", Mode = KsProcgenMode.Procedural,
            ConnectivityPolicy = KsProcgenConnectivityPolicy.PerIsland, Shape = shape!, EntranceDomain = domain,
        }, out var normalized, out issue))
        { _sceneDetail = issue?.Code ?? "InvalidSceneConnections"; return; }
        _sceneStatus = "ks-procgen-theme-connections-valid";
        _sceneDetail = normalized!.EntranceContract!.Configurations.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private void GenerateEditorScene(KsProcgenThemeSceneRequest request)
    {
        ReconcileScene();
        _sceneStatus = "ks-procgen-theme-scene-error";
        if (_sceneRoot != null) { _sceneDetail = "DiscardExistingSceneFirst"; return; }
        if (_savedRevision != _revision || _savedKey.Length == 0) { _sceneDetail = "SaveCurrentThemeFirst"; return; }
        if (_sceneGenerations >= MaximumSceneGenerations) { _sceneDetail = "SceneSessionGenerationLimit"; return; }
        if (!KsProcgenThemeSceneShape.TryBuild(request, out var shape, out var shapeIssue))
        { _sceneDetail = shapeIssue?.Code ?? "InvalidSceneShape"; return; }
        if (request.Connections == null || !request.Connections.TryBuild(out var domain, out shapeIssue))
        { _sceneDetail = shapeIssue?.Code ?? "InvalidSceneConnections"; return; }
        if (domain != null) { _sceneDetail = "OwnedStageContextCaptureRequired"; return; }
        var jobs = _entities.System<KsProcgenSavedThemeJobSystem>();
        if (!jobs.TryStart(this, Player, _savedKey, new()
        {
            RequestId = "SavedThemeRoom", Seed = request.Seed, Mode = KsProcgenMode.Procedural,
            ConnectivityPolicy = KsProcgenConnectivityPolicy.PerIsland,
            Shape = shape!,
        }, OnSceneJobChanged, out _sceneJob, out var issue))
        { _sceneDetail = issue?.Code ?? "SceneJobAdmissionFailed"; return; }
        _sceneGenerations++;
        _sceneRevision = _revision;
        _sceneGenerationOperation = request.OperationId;
        _sceneAttempts = []; _sceneSearchStatus = string.Empty; _sceneCleanupIssue = string.Empty; _sceneAtmosphere = null;
        _sceneStatus = "ks-procgen-theme-scene-queued";
    }

    private void OnSceneJobChanged()
    {
        if (_sceneEditorClosed || _sceneJob == null) return;
        if (_sceneJob.Released)
        {
            var releasedResult = _sceneJob.Result;
            _sceneJob = null;
            if (releasedResult != null) ApplyGenerationResult(releasedResult);
            else { _sceneStatus = "ks-procgen-theme-scene-error"; _sceneDetail = "SavedThemeJobReleased"; }
            _sceneReceipts[_sceneGenerationOperation] = (_sceneStatus, _sceneDetail);
            StateDirty(); return;
        }
        _sceneAttempts = _sceneJob.Attempts.ToArray();
        if (_entities.System<KsProcgenSavedThemeJobSystem>().Take(this, _sceneJob, out var result))
        {
            _sceneJob = null;
            ApplyGenerationResult(result!);
            _sceneReceipts[_sceneGenerationOperation] = (_sceneStatus, _sceneDetail);
        }
        StateDirty();
    }

    private void AbandonEditorJob()
    {
        if (_sceneJob == null) return;
        _entities.System<KsProcgenSavedThemeJobSystem>().Abandon(this, _sceneJob);
        _sceneJob = null;
    }

    private void ApplyGenerationResult(KsProcgenSavedThemeGenerationResult result)
    {
        var stage = result.Generation.Stage;
        var pending = result.Generation.PendingCleanup;
        _sceneRoot = stage?.MapUid ?? pending?.MapUid;
        _sceneMap = stage != null ? ((int) stage.MapId).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        _sceneGrid = result.Initialized && stage != null ? _entities.GetNetEntity(stage.GridUid).ToString() : string.Empty;
        _sceneStatus = result.Initialized ? "ks-procgen-theme-scene-generated" : "ks-procgen-theme-scene-error";
        _sceneDetail = result.Generation.Issue?.Code ?? (result.Initialized ? string.Empty : result.Generation.Status.ToString());
        _sceneCleanupIssue = result.CleanupIssue?.Code ?? pending?.IssueCode ?? string.Empty;
        _sceneSearchStatus = result.SearchStatus;
        _sceneAttempts = result.Attempts.ToArray();
        _sceneAtmosphere = result.Atmosphere is { } gas
            ? new(gas.RequiredTicks, gas.ObservedTicks, gas.Cycles, gas.IssueCode, Domains: gas.Domains?.ToArray())
            : null;
    }

    private void DiscardEditorScene()
    {
        ReconcileScene();
        if (_sceneRoot is not { } rootUid) { _sceneStatus = "ks-procgen-theme-scene-discarded"; _sceneDetail = string.Empty; return; }
        if (_entities.System<KsProcgenSceneManagementSystem>().Discard(rootUid, out var issue))
        {
            _sceneRoot = null; _sceneMap = _sceneGrid = string.Empty; _sceneRevision = -1;
            _sceneStatus = "ks-procgen-theme-scene-discarded"; _sceneDetail = string.Empty; _sceneCleanupIssue = string.Empty;
        }
        else
        {
            _sceneStatus = "ks-procgen-theme-scene-error";
            _sceneDetail = issue?.Code ?? "SceneCleanupUnverified";
            _sceneCleanupIssue = _sceneDetail;
        }
    }
}
