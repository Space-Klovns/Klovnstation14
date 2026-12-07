using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorPanel
{
    public event Action<KsProcgenThemeSceneRequest>? SceneRequested;
    private KsProcgenThemeSceneState _scene = new();
    private Guid? _scenePending;

    private void InitializeSceneControls()
    {
        InitializeConnectionControls();
        SceneShapeHelp.SetMessage(Loc.GetString("ks-procgen-theme-shape-help"));
        CustomSceneShape.OnToggled += _ => { SceneShapeEditor.Visible = CustomSceneShape.Pressed; UpdateButtons(); };
        SceneShape.Changed += UpdateButtons;
        ResizeSceneShape.OnPressed += args =>
        {
            if (ReadSceneDimensions(out var width, out var height, out _)) SceneShape.ResizeMask(width, height);
        };
        FillSceneShape.OnPressed += _ => SceneShape.Fill();
        ClearSceneShape.OnPressed += _ => SceneShape.ClearMask();
        SceneExplanation.SetMessage(Loc.GetString("ks-procgen-theme-scene-help"));
        SceneWidth.OnTextChanged += _ => UpdateButtons();
        SceneHeight.OnTextChanged += _ => UpdateButtons();
        SceneSeed.OnTextChanged += _ => UpdateButtons();
        GenerateScene.OnPressed += _ => RequestScene(KsProcgenThemeSceneAction.Generate);
        CancelScene.OnPressed += _ => RequestScene(KsProcgenThemeSceneAction.Cancel);
        SaveSceneProject.OnPressed += _ => RequestScene(KsProcgenThemeSceneAction.SaveProject);
        DiscardScene.OnPressed += _ => RequestScene(KsProcgenThemeSceneAction.Discard);
    }

    private bool ReadSceneDimensions(out int width, out int height, out int seed)
    {
        var validWidth = int.TryParse(SceneWidth.Text, NumberStyles.None, CultureInfo.InvariantCulture, out width) && width is >= 1 and <= 64;
        var validHeight = int.TryParse(SceneHeight.Text, NumberStyles.None, CultureInfo.InvariantCulture, out height) && height is >= 1 and <= 64;
        var validSeed = int.TryParse(SceneSeed.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out seed);
        return validWidth && validHeight && validSeed;
    }

    private void RequestScene(KsProcgenThemeSceneAction action)
    {
        if (!_loaded || _pending != null || _scenePending != null) return;
        var valid = ReadSceneDimensions(out var width, out var height, out var seed);
        if (action == KsProcgenThemeSceneAction.Generate &&
            (!valid || CustomConnections.Pressed || !SceneShapeValid(width, height) || !_scene.CanGenerate || !ReadValues().SameValues(_serverValues))) return;
        if (action == KsProcgenThemeSceneAction.SaveProject &&
            (!valid || !SceneShapeValid(width, height) || !_scene.CanSaveProject || !ReadValues().SameValues(_serverValues))) return;
        if (action == KsProcgenThemeSceneAction.ValidateConnections &&
            (!valid || !CustomConnections.Pressed || !SceneShapeValid(width, height) || _scene.JobActive || _scene.HasScene)) return;
        if (action == KsProcgenThemeSceneAction.Discard && (!_scene.HasScene || _scene.JobActive)) return;
        if (action == KsProcgenThemeSceneAction.Cancel && (!_scene.JobActive || _scene.CancellationRequested)) return;
        _scenePending = Guid.NewGuid();
        UpdateButtons();
        SceneStatus.SetMessage(Loc.GetString("ks-procgen-theme-scene-working"));
        SceneRequested?.Invoke(new()
        {
            DocumentId = _documentId, OperationId = _scenePending.Value, ExpectedRevision = _revision,
            Action = action, Width = width, Height = height, Seed = seed,
            EncloseShape = EncloseSceneShape.Pressed,
            CustomShape = (action is KsProcgenThemeSceneAction.Generate or KsProcgenThemeSceneAction.ValidateConnections or KsProcgenThemeSceneAction.SaveProject) && CustomSceneShape.Pressed,
            ShapeCells = (action is KsProcgenThemeSceneAction.Generate or KsProcgenThemeSceneAction.ValidateConnections or KsProcgenThemeSceneAction.SaveProject) && CustomSceneShape.Pressed ? SceneShape.CopyCells() : new(),
            Connections = CustomConnections.Pressed && (action is KsProcgenThemeSceneAction.Generate or KsProcgenThemeSceneAction.ValidateConnections or KsProcgenThemeSceneAction.SaveProject) ? ReadConnections() : new(),
        });
    }

    private void ApplySceneState(KsProcgenThemeSceneState state)
    {
        _scene = state;
        SceneProjectKey.Text = state.ProjectKey;
        if (_scenePending == state.AcknowledgedOperation) _scenePending = null;
        SceneStatus.SetMessage(Loc.GetString(state.Status, ("detail", state.Detail)));
        var phase = state.JobPhase switch
        {
            KsProcgenThemeJobPhase.Queued => "ks-procgen-theme-job-queued",
            KsProcgenThemeJobPhase.Definitions => "ks-procgen-theme-job-definitions",
            KsProcgenThemeJobPhase.Searching => "ks-procgen-theme-job-searching",
            KsProcgenThemeJobPhase.ObservingAtmosphere => "ks-procgen-theme-job-observing-atmosphere",
            _ => "ks-procgen-theme-job-idle",
        };
        SceneProgress.SetMessage(Loc.GetString(state.CancellationRequested ? "ks-procgen-theme-job-cancelling" : phase,
            ("count", state.Attempts.Length)));
        SceneCleanup.Visible = state.CleanupIssueCode.Length != 0;
        SceneCleanup.SetMessage(Loc.GetString("ks-procgen-theme-scene-cleanup", ("reason", state.CleanupIssueCode)));
        SceneAttempts.SetMessage(state.SearchStatus.Length == 0 ? string.Empty :
            Loc.GetString("ks-procgen-theme-scene-attempts", ("count", state.Attempts.Length), ("status", state.SearchStatus)) +
            "\n" + string.Join("\n", state.Attempts.Select(attempt => Loc.GetString("ks-procgen-theme-scene-attempt",
                ("number", attempt.Number), ("candidate", attempt.CandidateOrdinal), ("phase", attempt.Phase),
                ("reason", attempt.IssueCode), ("retired", attempt.RetirementVerified.ToString())))));
        var evidence = Loc.GetString(state.HasScene ? "ks-procgen-theme-scene-evidence" : "ks-procgen-theme-scene-empty",
            ("revision", state.Revision), ("map", state.Map), ("root", state.Root), ("grid", state.Grid));
        if (state.Atmosphere is { } gas)
            evidence += "\n" + Loc.GetString("ks-procgen-hosted-operating-gas", ("required", gas.RequiredTicks),
                ("ticks", gas.ObservedTicks), ("cycles", gas.Cycles),
                ("result", gas.Issue ?? Loc.GetString("ks-procgen-hosted-operating-gas-stable")));
        SceneEvidence.SetMessage(evidence);
    }

    private void WriteOpeningScene(KsProcgenSceneAuthoringValues values)
    {
        if (!values.TryBuild(out var request, out _)) return;
        _applyingState = true;
        try
        {
            SceneWidth.Text = values.Width.ToString(CultureInfo.InvariantCulture); SceneHeight.Text = values.Height.ToString(CultureInfo.InvariantCulture);
            SceneSeed.Text = values.Seed.ToString(CultureInfo.InvariantCulture);
            CustomSceneShape.Pressed = values.CustomShape; SceneShapeEditor.Visible = values.CustomShape;
            EncloseSceneShape.Pressed = values.EncloseShape;
            if (values.CustomShape) SceneShape.TrySetMask(values.Width, values.Height, request!.Shape.Cells);
            else { SceneShape.ResizeMask(values.Width, values.Height); SceneShape.Fill(); }
            WriteConnections(values.Connections);
        }
        finally { _applyingState = false; }
    }

    private bool SceneShapeValid(int width, int height) => !CustomSceneShape.Pressed ||
        SceneShape.Count > 0 && SceneShape.Columns == width && SceneShape.Rows == height;

    private void UpdateSceneButtons(bool pending, bool dirty)
    {
        var dimensions = ReadSceneDimensions(out var width, out var height, out _);
        GenerateScene.Disabled = pending || dirty || CustomConnections.Pressed || !_scene.CanGenerate || !dimensions || !SceneShapeValid(width, height);
        var shapeLocked = _scenePending != null || _scene.JobActive || _scene.HasScene;
        UpdateConnectionButtons(shapeLocked, dimensions, width, height);
        SceneWidth.Editable = SceneHeight.Editable = SceneSeed.Editable = !shapeLocked;
        CustomSceneShape.Disabled = shapeLocked;
        SceneShape.Editable = !shapeLocked;
        FillSceneShape.Disabled = ClearSceneShape.Disabled = shapeLocked;
        SaveSceneProject.Disabled = pending || dirty || !_scene.CanSaveProject || !dimensions || !SceneShapeValid(width, height);
        ResizeSceneShape.Disabled = shapeLocked || !dimensions;
        SceneShapeStatus.SetMessage(Loc.GetString("ks-procgen-theme-shape-status", ("count", SceneShape.Count),
            ("width", SceneShape.Columns), ("height", SceneShape.Rows)) +
            (dimensions && SceneShape.Columns == width && SceneShape.Rows == height ? string.Empty :
                "\n" + Loc.GetString("ks-procgen-theme-shape-dimensions")));
        DiscardScene.Disabled = pending || !_scene.HasScene;
        CancelScene.Disabled = _pending != null || _scenePending != null || !_scene.JobActive || _scene.CancellationRequested;
    }
}
