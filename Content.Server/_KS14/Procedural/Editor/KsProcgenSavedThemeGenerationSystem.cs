using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

public sealed record KsProcgenSavedThemeGenerationResult(KsProcgenOwnedStageResult Generation, KsProcgenIssue? CleanupIssue)
{
    public bool Initialized => Generation.Status == KsProcgenOwnedStageStatus.InitializedPreview && Generation.Stage != null && CleanupIssue == null;
    public IReadOnlyList<KsProcgenThemeSceneAttempt> Attempts { get; init; } = [];
    public string SearchStatus { get; init; } = string.Empty;
    internal KsProcgenAtmosphereObservation? Atmosphere { get; init; }
}

/// <summary>Generate real native interiors from immutable saved styles through the existing owned search.</summary>
public sealed partial class KsProcgenSavedThemeGenerationSystem : EntitySystem
{
    [Dependency] private KsProcgenThemeLibrarySystem _themes = default!;
    [Dependency] private KsProcgenOwnedStageSystem _stages = default!;
    [Dependency] private KsProcgenPrototypeManifestSystem _definitions = default!;

    /// <summary>Capture one immutable project area, then share the bounded native initialization portfolio.</summary>
    public KsProcgenSavedThemeGenerationResult Generate(string savedThemeKey, KsProcgenRequest request,
        CancellationToken cancellationToken = default)
    {
        KsProcgenOwnedNativeSearchResult? searched = null;
        KsProcgenSavedThemeGenerationResult Failure(KsProcgenOwnedStageStatus status, KsProcgenIssue issue)
        {
            var stage = searched?.Stage;
            KsProcgenIssue? cleanupIssue = searched?.CleanupIssue;
            if (stage != null && cleanupIssue == null)
            {
                try
                {
                    if (_stages.Discard(stage, out cleanupIssue, chargeSearchWork: true)) stage = null;
                }
                catch (Exception exception)
                {
                    Log.Debug($"Saved-theme result cleanup failed: {exception}");
                    cleanupIssue = new("SavedThemeCleanupFailure", "Captured recovery remains registered.");
                }
            }
            return new(new(status, issue, stage, searched?.StageResult?.Proposal)
                { PendingCleanup = searched?.PendingCleanup }, cleanupIssue);
        }
        if (request == null || request.Mode != KsProcgenMode.Procedural)
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, new("SavedThemeProceduralRequestRequired", "A procedural request is required."));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var failure = CaptureProject(savedThemeKey, request, out var project, cancellationToken);
            if (failure != null) return failure;
            failure = CaptureDefinitions(project!, out var definitions, cancellationToken);
            if (failure != null) return failure;
            searched = _stages.SearchInitialization(project!.Areas[0], definitions!, maximumAttempts: 16,
                maximumAllocations: KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage,
                planningBudgets: new() { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64 },
                stageBudgets: new() { PrototypeCapture = definitions!.Limits }, cancellationToken: cancellationToken);
            return ProjectResult(searched);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { return Failure(KsProcgenOwnedStageStatus.Cancelled, new("SavedThemeGenerationCancelled", "Generation was cancelled.")); }
        catch (Exception exception)
        {
            Log.Debug($"Saved-theme generation failed: {exception}");
            return Failure(KsProcgenOwnedStageStatus.EngineFailure, new("SavedThemeGenerationFailure", "Native generation failed."));
        }
    }
}
