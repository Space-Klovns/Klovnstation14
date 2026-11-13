using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

public sealed record KsProcgenSavedThemeGenerationResult(KsProcgenOwnedStageResult Generation, KsProcgenIssue? CleanupIssue)
{
    public bool Initialized => Generation.Status == KsProcgenOwnedStageStatus.InitializedPreview && Generation.Stage != null;
}

/// <summary>Generate real native interiors from immutable saved styles through the existing owned pipeline.</summary>
public sealed partial class KsProcgenSavedThemeGenerationSystem : EntitySystem
{
    [Dependency] private KsProcgenThemeLibrarySystem _themes = default!;
    [Dependency] private KsProcgenOwnedStageSystem _stages = default!;

    /// <summary>Accept arbitrary procedural masks; host/preservation and unsupported modes keep the native guards.</summary>
    public KsProcgenSavedThemeGenerationResult Generate(string savedThemeKey, KsProcgenRequest request,
        CancellationToken cancellationToken = default)
    {
        KsProcgenSavedThemeGenerationResult Fail(string code) => new(new(KsProcgenOwnedStageStatus.InvalidInput,
            new(code, "A saved theme and procedural request are required."), null, null), null);
        if (request == null || request.Mode != KsProcgenMode.Procedural) return Fail("SavedThemeProceduralRequestRequired");
        KsProcgenOwnedStage? stage = null;
        KsProcgenOwnedStageResult? generated = null;
        KsProcgenOwnedStageResult result;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_themes.TryCaptureCatalog(savedThemeKey, out var catalog, out var issue))
                return new(new(KsProcgenOwnedStageStatus.InvalidInput, issue, null, null), null);
            generated = _stages.TryGenerate(request, "Theme", content: catalog,
                planningBudgets: new() { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64 },
                cancellationToken: cancellationToken);
            stage = generated.Stage;
            if (stage == null) return new(generated, null);
            result = _stages.TryInitialize(stage, cancellationToken: cancellationToken) with { Proposal = generated.Proposal };
            if (result.Status == KsProcgenOwnedStageStatus.InitializedPreview) return new(result, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { result = new(KsProcgenOwnedStageStatus.Cancelled, new("SavedThemeGenerationCancelled", "Generation was cancelled."), null, generated?.Proposal); }
        catch (Exception exception)
        {
            Log.Debug($"Saved-theme generation failed: {exception}");
            result = new(KsProcgenOwnedStageStatus.EngineFailure, new("SavedThemeGenerationFailure", "Native generation failed."), null, generated?.Proposal);
        }
        if (stage == null) return new(result, null);
        // Lifecycle failure may already have retired its component. Verify recorded retirement,
        // preserving the original issue and independent cleanup ownership on every failure path.
        try
        {
            if (_stages.Discard(stage, out var cleanupIssue, chargeSearchWork: false)) return new(result, null);
            return new(result with { Stage = stage }, cleanupIssue);
        }
        catch (Exception exception)
        {
            Log.Debug($"Saved-theme generation cleanup failed: {exception}");
            return new(result with { Stage = stage }, new("SavedThemeCleanupFailure", "Captured recovery remains registered."));
        }
    }
}
