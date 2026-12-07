using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectGenerationSystem
{
    /// <summary>Release a successful batch or retry failed cleanup through its existing owners.</summary>
    internal bool Discard(KsProcgenProjectGenerationResult result)
    {
        if (_active || _operations.Active || result == null || result.Stages == null ||
            (long) result.Stages.Count + result.PendingAllocations.Count > KsProcgenProject.MaximumAreas) return false;
        _active = true;
        try
        {
            var provisional = ReleaseProvisional(result.PendingAllocations, out _, chargeSearchWork: false);
            var retained = Release(result.Stages, out _, chargeSearchWork: false);
            return provisional.Count == 0 && retained.Count == 0;
        }
        finally { _active = false; }
    }

    private sealed record AreaGeneration(bool Succeeded, bool Initialized, KsProcgenStageHandle? Stage,
        KsProcgenIssue? Issue, IReadOnlyList<KsProcgenNativeSearchAttempt> Attempts,
        KsProcgenProvisionalCleanup? PendingCleanup);

    private static KsProcgenStageKind GetStageKind(KsProcgenProjectArea area) => area.Request.Mode switch
    {
        KsProcgenMode.Prefabs => KsProcgenStageKind.SourceLayout,
        KsProcgenMode.Procedural when !area.Request.HasConstantRegions => KsProcgenStageKind.Owned,
        _ => KsProcgenStageKind.Hybrid,
    };

    private AreaGeneration GenerateArea(KsProcgenProject project, KsProcgenProjectArea area, KsProcgenPrototypeManifest definitions,
        KsProcgenRoomMapManifest? maps, KsProcgenRoomEntityExtraction? extraction, CancellationToken cancellationToken)
    {
        switch (GetStageKind(area))
        {
            case KsProcgenStageKind.Owned:
                var pure = _generated.SearchInitialization(area, definitions, maximumAllocations: 256,
                    stageBudgets: new() { PrototypeCapture = definitions.Limits }, cancellationToken: cancellationToken);
                var pureInitialized = pure.Status == KsProcgenSourceSearchStatus.Initialized && pure.Stage != null;
                return new(pureInitialized, pureInitialized, pure.Stage,
                    pure.Issue ?? (pureInitialized ? null : new("ProjectProcedural" + pure.Status,
                        "The bounded procedural initialization search did not retain an initialized scene.")), pure.AttemptReports, pure.PendingCleanup);
            case KsProcgenStageKind.SourceLayout when maps != null && extraction != null && area.Request.HasConstantRegions:
                var searched = _sources.SearchInitialization(project, area.Id, maps, extraction,
                    maximumAllocations: 256, cancellationToken: cancellationToken);
                var sourceInitialized = searched.Status == KsProcgenSourceSearchStatus.Initialized && searched.Stage != null;
                return new(sourceInitialized, sourceInitialized, searched.Stage,
                    searched.Issue ?? (sourceInitialized ? null : new("ProjectSource" + searched.Status,
                        "The bounded source initialization search did not retain an initialized scene.")), [], searched.PendingCleanup);
            case KsProcgenStageKind.SourceLayout when maps != null && extraction != null:
                var copied = _sources.TryGenerate(project, area.Id, maps, extraction, out var source, out var issue,
                    cancellationToken: cancellationToken);
                var pendingSource = _sources.PendingCleanup;
                return new(copied, false, source, issue, [], pendingSource.Count == 0 ? null : pendingSource[0]);
            case KsProcgenStageKind.Hybrid when maps != null && extraction != null:
                var combined = _hybrids.SearchInitialization(project, area.Id, maps, extraction,
                    maximumAllocations: 256, generatedBudgets: new() { PrototypeCapture = extraction.Definitions.Limits },
                    cancellationToken: cancellationToken);
                var combinedInitialized = combined.Status == KsProcgenSourceSearchStatus.Initialized && combined.Stage != null;
                return new(combinedInitialized, combinedInitialized, combined.Stage,
                    combined.Issue ?? (combinedInitialized ? null : new("ProjectHybrid" + combined.Status,
                        "The bounded hybrid initialization search did not retain an initialized scene.")), combined.AttemptReports, combined.PendingCleanup);
            default:
                return new(false, false, null, new("ProjectGenerationModeUnsupported",
                    "This area requires a supported mode and captured room inputs."), [], null);
        }
    }

    private IReadOnlyList<KsProcgenProjectProvisionalCleanup> ReleaseProvisional(
        IReadOnlyList<KsProcgenProjectProvisionalCleanup> allocations,
        out IReadOnlyList<KsProcgenProjectCleanupFailure> failures, bool chargeSearchWork = true)
    {
        var remaining = new List<KsProcgenProjectProvisionalCleanup>();
        var failed = new List<KsProcgenProjectCleanupFailure>();
        for (var index = allocations.Count - 1; index >= 0; index--)
        {
            var entry = allocations[index];
            if (_provisionalCleanup.Discard(entry.Recovery, out var issue, chargeSearchWork: chargeSearchWork)) continue;
            remaining.Add(entry);
            failed.Add(new(entry.AreaId, issue?.Code ?? entry.Recovery.IssueCode));
        }
        remaining.Reverse(); failed.Reverse();
        failures = failed.AsReadOnly(); return remaining.AsReadOnly();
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
                    KsProcgenOwnedStage generated => _generated.Discard(generated, out issue, chargeSearchWork: chargeSearchWork),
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
