using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

internal enum KsProcgenProjectGenerationStatus : byte
{
    Initialized, InvalidInput, LoadFailed, PreparationFailed, GenerationFailed,
    InitializationFailed, ContextDrift, Cancelled, EngineFailure, CleanupFailed,
}

internal sealed record KsProcgenProjectAreaStage(string AreaId, KsProcgenStageHandle Stage);
internal sealed record KsProcgenProjectAreaAttempts(string AreaId, IReadOnlyList<KsProcgenHybridSearchAttempt> Attempts);
internal sealed record KsProcgenProjectCleanupFailure(string AreaId, string Code);

/// <summary>Stages are separate paused maps, not a joined map or an operational/publication receipt.</summary>
internal sealed record KsProcgenProjectGenerationResult(KsProcgenProjectGenerationStatus Status,
    string? DocumentId, int? Revision, IReadOnlyList<KsProcgenProjectAreaStage> Stages,
    string? FailedArea, KsProcgenIssue? Issue)
{
    internal IReadOnlyList<KsProcgenProjectAreaAttempts> AttemptReports { get; init; } = [];
    internal IReadOnlyList<KsProcgenProjectCleanupFailure> CleanupFailures { get; init; } = [];
}

/// <summary>
/// Restores saved inputs before allocation and delegates to the existing native stage owners.
/// A failed batch releases its retained maps; global startup side effects remain an R17 gate.
/// This internal API grants no editor permission or authority to publish a map.
/// </summary>
public sealed partial class KsProcgenProjectGenerationSystem : EntitySystem
{
    [Dependency] private KsProcgenProjectLibrarySystem _library = default!;
    [Dependency] private KsProcgenRoomMapCaptureSystem _maps = default!;
    [Dependency] private KsProcgenPrototypeManifestSystem _definitions = default!;
    [Dependency] private KsProcgenOwnedStageSystem _generated = default!;
    [Dependency] private KsProcgenSourceStageSystem _sources = default!;
    [Dependency] private KsProcgenHybridStageSystem _hybrids = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    private bool _active;

    /// <summary>
    /// Requires native attachments; legacy declaration-only files cannot silently recapture inputs.
    /// The expected revision prevents an editor job from staging a different saved document.
    /// At most 64 areas and 256 cumulative allocations per area use the existing stage limits.
    /// </summary>
    internal KsProcgenProjectGenerationResult GenerateStored(string key, string expectedDocumentId,
        int expectedRevision, CancellationToken cancellationToken = default)
    {
        var stages = new List<KsProcgenProjectAreaStage>();
        var attemptReports = new List<KsProcgenProjectAreaAttempts>();
        IReadOnlyList<KsProcgenProjectAreaStage> pendingCleanup = [];
        IReadOnlyList<KsProcgenProjectCleanupFailure> cleanupFailures = [];
        KsProcgenProject? project = null;
        string? areaId = null;
        KsProcgenProjectGenerationResult Result(KsProcgenProjectGenerationStatus status, KsProcgenIssue? issue = null) =>
            new(status, project?.DocumentId, project?.Revision, Array.AsReadOnly(stages.ToArray()), areaId, issue)
                { AttemptReports = Array.AsReadOnly(attemptReports.ToArray()) };
        if (_active || _operations.Active || string.IsNullOrWhiteSpace(expectedDocumentId) || expectedDocumentId.Length > 128 || expectedRevision < 0)
            return Result(KsProcgenProjectGenerationStatus.InvalidInput);
        _active = true;
        var success = false;
        KsProcgenProjectGenerationResult result;
        try
        {
            result = Execute();
            success = result.Status == KsProcgenProjectGenerationStatus.Initialized;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { result = Result(KsProcgenProjectGenerationStatus.Cancelled); }
        catch (Exception exception)
        {
            Log.Debug($"Saved project staging failed: {exception}");
            result = Result(KsProcgenProjectGenerationStatus.EngineFailure);
        }
        finally
        {
            // Keep the reentrancy guard throughout cleanup and its synchronous callbacks.
            try { if (!success) pendingCleanup = Release(stages, out cleanupFailures); }
            finally { _active = false; }
        }
        if (success) return result;
        return result with
        {
            Status = pendingCleanup.Count != 0 ? KsProcgenProjectGenerationStatus.CleanupFailed :
                cancellationToken.IsCancellationRequested ? KsProcgenProjectGenerationStatus.Cancelled : result.Status,
            Stages = pendingCleanup, CleanupFailures = cleanupFailures,
        };

        KsProcgenProjectGenerationResult Execute()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_library.TryLoadForGeneration(key, out project, out var definitions, out var maps,
                    out var issue, cancellationToken: cancellationToken))
                return Result(KsProcgenProjectGenerationStatus.LoadFailed, issue: issue);
            if (project!.DocumentId != expectedDocumentId || project.Revision != expectedRevision)
                return Result(KsProcgenProjectGenerationStatus.InvalidInput,
                    issue: new("ProjectGenerationRevisionConflict", "The saved project must match the requested document and revision."));
            if (definitions == null)
                return Result(KsProcgenProjectGenerationStatus.PreparationFailed,
                    issue: new("ProjectGenerationNativeInputsRequired", "Save native inputs before generating this project."));
            if (project.Areas.Count == 0)
                return Result(KsProcgenProjectGenerationStatus.InvalidInput,
                    issue: new("ProjectGenerationAreasRequired", "At least one project area is required."));
            if (_ownership.RetainedStageCount + project.Areas.Count > KsProcgenStageOwnershipSystem.MaximumRetainedStages ||
                project.Areas.GroupBy(area => area.Request.CopyRequest().Mode switch
                {
                    KsProcgenMode.Procedural => KsProcgenStageKind.Owned,
                    KsProcgenMode.Prefabs => KsProcgenStageKind.SourceLayout,
                    _ => KsProcgenStageKind.Hybrid,
                }).Any(group => _ownership.Count(group.Key) + group.Count() > KsProcgenStageOwnershipSystem.MaximumRetainedPerKind))
                return Result(KsProcgenProjectGenerationStatus.PreparationFailed,
                    issue: new("ProjectGenerationRetentionBudget", "Release existing stages or reduce the project batch before generation."));
            var needsMaps = project.Areas.Any(area => area.Request.CopyRequest().Mode != KsProcgenMode.Procedural);
            if (needsMaps && maps == null)
                return Result(KsProcgenProjectGenerationStatus.PreparationFailed,
                    issue: new("ProjectGenerationRoomMapsRequired", "Prefab and hybrid areas require saved room-map artifacts."));
            KsProcgenRoomEntityExtraction? extraction = null;
            if (needsMaps && !_maps.TryExtractRoomEntities(project, maps!, out extraction, out issue,
                    cancellationToken: cancellationToken))
                return Result(KsProcgenProjectGenerationStatus.PreparationFailed, issue: issue);
            foreach (var area in project.Areas.OrderBy(area => area.Id, StringComparer.Ordinal))
            {
                areaId = area.Id;
                cancellationToken.ThrowIfCancellationRequested();
                if (!_definitions.Matches(definitions, out issue, cancellationToken: cancellationToken))
                    return Result(KsProcgenProjectGenerationStatus.ContextDrift, issue: issue);
                var generated = GenerateArea(project, area, definitions, maps, extraction, out var stage, out issue,
                    out var alreadyInitialized, out var areaAttempts, cancellationToken);
                if (areaAttempts.Count != 0) attemptReports.Add(new(area.Id, areaAttempts));
                // Record any returned ownership even if a delegated call reports failure.
                if (stage != null) stages.Add(new(area.Id, stage));
                if (!generated || stage == null)
                    return Result(KsProcgenProjectGenerationStatus.GenerationFailed, issue: issue);
                if (!alreadyInitialized && !Initialize(stage, out issue, cancellationToken))
                    return Result(KsProcgenProjectGenerationStatus.InitializationFailed, issue: issue);
            }
            areaId = null;
            cancellationToken.ThrowIfCancellationRequested();
            if (!_definitions.Matches(definitions, out issue, cancellationToken: cancellationToken))
                return Result(KsProcgenProjectGenerationStatus.ContextDrift, issue: issue);
            if (extraction != null && !_definitions.Matches(extraction.Definitions, out issue, cancellationToken: cancellationToken))
                return Result(KsProcgenProjectGenerationStatus.ContextDrift, issue: issue);
            foreach (var entry in stages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_ownership.Owns(entry.Stage) ||
                    entry.Stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized ||
                    _ownership.PauseIssue(entry.Stage, "ProjectGeneration") is { })
                {
                    areaId = entry.AreaId;
                    return Result(KsProcgenProjectGenerationStatus.ContextDrift,
                        issue: new("ProjectGenerationStageDrift", "An earlier area lost ownership, initialization or pause state."));
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Result(KsProcgenProjectGenerationStatus.Initialized);
        }
    }
}
