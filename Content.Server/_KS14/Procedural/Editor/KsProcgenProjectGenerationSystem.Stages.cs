using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectGenerationSystem
{
    /// <summary>Release a successful batch or retry failed cleanup through its existing owners.</summary>
    internal bool Discard(KsProcgenProjectGenerationResult result)
    {
        if (_active || _operations.Active || result == null || result.Stages == null ||
            result.Stages.Count > KsProcgenProject.MaximumAreas) return false;
        _active = true;
        try
        {
            Release(result.Stages);
            foreach (var entry in result.Stages)
                if (entry.Stage.Active) return false;
            return true;
        }
        finally { _active = false; }
    }

    private bool GenerateArea(KsProcgenProject project, KsProcgenProjectArea area, KsProcgenPrototypeManifest definitions,
        KsProcgenRoomMapManifest? maps, KsProcgenRoomEntityExtraction? extraction,
        out KsProcgenStageHandle? stage, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        stage = null; issue = null;
        switch (area.Request.CopyRequest().Mode)
        {
            case KsProcgenMode.Procedural:
                var result = _generated.TryGenerate(area, stageBudgets: new() { PrototypeCapture = definitions.Limits },
                    cancellationToken: cancellationToken, capturedDefinitions: definitions);
                stage = result.Stage; issue = result.Issue;
                return result.Status == KsProcgenOwnedStageStatus.PositionedPreview && stage != null;
            case KsProcgenMode.Prefabs when maps != null && extraction != null:
                var copied = _sources.TryGenerate(project, area.Id, maps, extraction, out var source, out issue,
                    cancellationToken: cancellationToken);
                stage = source; return copied;
            case KsProcgenMode.Hybrid when maps != null && extraction != null:
                var combined = _hybrids.TryGenerate(project, area.Id, maps, extraction, out var hybrid, out issue,
                    generatedBudgets: new() { PrototypeCapture = extraction.Definitions.Limits }, cancellationToken: cancellationToken);
                stage = hybrid; return combined;
            default:
                issue = new("ProjectGenerationModeUnsupported", "This area requires a supported mode and captured room inputs.");
                return false;
        }
    }

    private bool Initialize(KsProcgenStageHandle stage, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        issue = null;
        if (stage is KsProcgenOwnedStage generated)
        {
            var result = _generated.TryInitialize(generated, cancellationToken: cancellationToken);
            issue = result.Issue;
            return result.Status == KsProcgenOwnedStageStatus.InitializedPreview;
        }
        var initialized = stage switch
        {
            KsProcgenSourceStage source => _sources.TryInitialize(source, cancellationToken: cancellationToken),
            KsProcgenHybridStage hybrid => _hybrids.TryInitialize(hybrid, cancellationToken: cancellationToken),
            _ => new(KsProcgenStageInitializationStatus.InvalidInput, "ProjectGenerationStageUnsupported"),
        };
        if (initialized.Status == KsProcgenStageInitializationStatus.Initialized) return true;
        issue = new(initialized.IssueCode ?? "ProjectGenerationInitializationFailed", "An area could not finish paused initialization.");
        return false;
    }

    private void Release(IReadOnlyList<KsProcgenProjectAreaStage> stages)
    {
        // Release in reverse order and continue after failure, preserving every still-active handle.
        for (var index = stages.Count - 1; index >= 0; index--)
        {
            var stage = stages[index].Stage;
            if (!stage.Active) continue;
            try
            {
                switch (stage)
                {
                    case KsProcgenOwnedStage generated: _generated.Discard(generated); break;
                    case KsProcgenSourceStage source: _sources.Discard(source); break;
                    case KsProcgenHybridStage hybrid: _hybrids.Discard(hybrid); break;
                }
            }
            catch (Exception exception) { Log.Debug($"Project area cleanup failed: {exception}"); }
        }
    }
}
