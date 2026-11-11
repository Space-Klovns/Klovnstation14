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
            return Release(result.Stages, out _, chargeSearchWork: false).Count == 0;
        }
        finally { _active = false; }
    }

    private bool GenerateArea(KsProcgenProject project, KsProcgenProjectArea area, KsProcgenPrototypeManifest definitions,
        KsProcgenRoomMapManifest? maps, KsProcgenRoomEntityExtraction? extraction,
        out KsProcgenStageHandle? stage, out KsProcgenIssue? issue, out bool alreadyInitialized,
        out IReadOnlyList<KsProcgenHybridSearchAttempt> attempts, CancellationToken cancellationToken)
    {
        stage = null; issue = null; alreadyInitialized = false; attempts = [];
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
                var combined = _hybrids.SearchInitialization(project, area.Id, maps, extraction,
                    maximumAllocations: 256, generatedBudgets: new() { PrototypeCapture = extraction.Definitions.Limits },
                    cancellationToken: cancellationToken);
                stage = combined.Stage; attempts = combined.AttemptReports;
                alreadyInitialized = combined.Status == KsProcgenSourceSearchStatus.Initialized && stage != null;
                issue = combined.Issue ?? (alreadyInitialized ? null :
                    new("ProjectHybrid" + combined.Status, "The bounded hybrid initialization search did not retain an initialized scene."));
                return alreadyInitialized;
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

    private IReadOnlyList<KsProcgenProjectAreaStage> Release(IReadOnlyList<KsProcgenProjectAreaStage> stages,
        out IReadOnlyList<KsProcgenProjectCleanupFailure> failures, bool chargeSearchWork = true)
    {
        var remaining = new List<KsProcgenProjectAreaStage>();
        var failed = new List<KsProcgenProjectCleanupFailure>();
        // Active=false can precede a cleanup exception. Every recorded handle needs an actual
        // retirement observation, including handles already retired by the initialization lifecycle.
        for (var index = stages.Count - 1; index >= 0; index--)
        {
            var entry = stages[index];
            KsProcgenIssue? issue = null;
            try
            {
                var discarded = entry.Stage switch
                {
                    KsProcgenOwnedStage generated => _generated.Discard(generated, out issue),
                    KsProcgenSourceStage source => _sources.Discard(source, out issue, chargeSearchWork: chargeSearchWork),
                    KsProcgenHybridStage hybrid => _hybrids.Discard(hybrid, out issue, chargeSearchWork: chargeSearchWork),
                    _ => false,
                };
                if (discarded) continue;
            }
            catch (Exception exception)
            {
                Log.Debug($"Project area cleanup failed: {exception}");
                issue = new("ProjectAreaCleanupFailure", "Area cleanup threw before captured retirement could be verified.");
            }
            remaining.Add(entry);
            failed.Add(new(entry.AreaId, issue?.Code ?? "ProjectAreaCleanupUnsupported"));
        }
        remaining.Reverse(); failed.Reverse();
        failures = failed.AsReadOnly(); return remaining.AsReadOnly();
    }
}
