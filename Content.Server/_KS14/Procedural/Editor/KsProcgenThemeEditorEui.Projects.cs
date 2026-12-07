using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorEui
{
    private readonly KsProcgenSceneAuthoringValues? _openingScene;
    private string _sceneProjectKey = string.Empty;
    private int _sceneProjectSaves;

    internal KsProcgenThemeEditorEui(KsProcgenEditorProjectSeed seed) : this()
    {
        _values = seed.Values.Theme.Copy(); _draftUtilities = seed.Utilities;
        _baseOrigin = seed.Values.ElectricalBaseOrigin; _openingScene = seed.Values.Scene.Copy();
        _sceneProjectKey = seed.Key; _status = "ks-procgen-theme-project-loaded"; _detail = seed.Key;
    }

    private void SaveEditorProject(KsProcgenThemeSceneRequest request)
    {
        _sceneStatus = "ks-procgen-theme-scene-error";
        if (_sceneRoot != null) { _sceneDetail = "DiscardExistingSceneFirst"; return; }
        if (_savedRevision != _revision || _savedKey.Length == 0) { _sceneDetail = "SaveCurrentThemeFirst"; return; }
        if (_sceneProjectSaves >= 8) { _sceneDetail = "SceneProjectSaveLimit"; return; }
        if (!KsProcgenThemeSceneShape.TryBuild(request, out _, out var issue) || request.Connections == null ||
            !request.Connections.TryBuild(out _, out issue))
        { _sceneDetail = issue?.Code ?? "InvalidSceneConnections"; return; }
        var scene = KsProcgenSceneAuthoringValues.Capture(request);
        if (!scene.TryBuild(out var input, out issue)) { _sceneDetail = issue?.Code ?? "InvalidEditorProjectShape"; return; }
        var failure = _entities.System<KsProcgenSavedThemeGenerationSystem>().CaptureProject(_savedKey, input!, out var project, cancellationToken: default);
        if (failure != null) { _sceneDetail = failure.Generation.Issue?.Code ?? "ProjectCaptureFailed"; return; }
        var form = new KsProcgenEditorProjectValues { Theme = _values.Copy(), Scene = scene, ElectricalBaseOrigin = _baseOrigin };
        if (!_entities.System<KsProcgenProjectLibrarySystem>().TrySaveEditor(project!, form, out var key, out issue))
        { _sceneDetail = issue?.Code ?? "ProjectSaveFailed"; return; }
        _sceneProjectSaves++; _sceneProjectKey = key!;
        _sceneStatus = "ks-procgen-theme-project-saved"; _sceneDetail = key!;
    }
}
