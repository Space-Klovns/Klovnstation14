using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenSavedThemeGenerationSystem
{
    internal static KsProcgenSavedThemeGenerationResult Failure(KsProcgenOwnedStageStatus status, string code) =>
        new(new(status, new(code, "The native generation operation did not complete."), null, null), null);

    internal KsProcgenSavedThemeGenerationResult? CaptureProject(string savedThemeKey, KsProcgenRequest request,
        out KsProcgenProject? project, CancellationToken cancellationToken)
    {
        project = null;
        cancellationToken.ThrowIfCancellationRequested();
        KsProcgenSavedThemeGenerationResult Invalid(KsProcgenIssue issue) => new(new(KsProcgenOwnedStageStatus.InvalidInput, issue, null, null), null);
        if (request == null || request.Mode != KsProcgenMode.Procedural)
            return Failure(KsProcgenOwnedStageStatus.InvalidInput, "SavedThemeProceduralRequestRequired");
        if (!_themes.TryLoadWithUtilities(savedThemeKey, out _, out var draft, out var utilities, out var issue)) return Invalid(issue!);
        if (!KsProcgenRequestSnapshot.TryCapture(ProtoMan, request, out var capturedRequest, out issue, draft: utilities)) return Invalid(issue!);
        var canonicalRequest = capturedRequest!.CopyRequest();
        if (!KsProcgenProject.TryCapture(ProtoMan, new()
        {
            DocumentId = draft!.DocumentId, Revision = draft.Revision, Content = draft.CopySpec(), Utilities = utilities!.CopySpec(),
            Areas = new(StringComparer.Ordinal) { [canonicalRequest.RequestId] = new() { Request = canonicalRequest, Theme = "Theme" } },
        }, out project, out issue)) return Invalid(issue!);
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    internal KsProcgenSavedThemeGenerationResult? CaptureDefinitions(KsProcgenProject project,
        out KsProcgenPrototypeManifest? definitions, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_definitions.TryCapture(KsProcgenPrototypeManifestSystem.ProjectCandidateEntityIds(project),
                KsProcgenPrototypeManifestSystem.ProjectCandidateTileIds(project), out definitions, out var issue,
                cancellationToken: cancellationToken)) return null;
        var status = cancellationToken.IsCancellationRequested ? KsProcgenOwnedStageStatus.Cancelled :
            issue!.Code.EndsWith("Budget", StringComparison.Ordinal) ? KsProcgenOwnedStageStatus.BudgetExceeded :
            issue.Code.StartsWith("Unsupported", StringComparison.Ordinal) ? KsProcgenOwnedStageStatus.UnsupportedContent :
            KsProcgenOwnedStageStatus.InvalidInput;
        return new(new(status, issue, null, null), null);
    }

    internal IEnumerator<KsProcgenOwnedNativeSearchProgress> BeginSearch(KsProcgenProject project,
        KsProcgenPrototypeManifest definitions, CancellationToken cancellationToken) =>
        _stages.SearchInitializationSteps(project.Areas[0], definitions, maximumAttempts: 16,
            maximumAllocations: KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage,
            planningBudgets: new() { MinimumRoomCells = 1, PreferredMaximumRoomCells = 64 },
            stageBudgets: new() { PrototypeCapture = definitions.Limits }, cancellationToken: cancellationToken,
            willObserveAtmosphere: true).GetEnumerator();

    internal static KsProcgenThemeSceneAttempt[] ProjectAttempts(IReadOnlyList<KsProcgenNativeSearchAttempt> attempts) =>
        attempts.Select(attempt => new KsProcgenThemeSceneAttempt(attempt.Ordinal,
            attempt.ProceduralCandidateOrdinal ?? -1, attempt.Phase.ToString(), attempt.IssueCode ?? string.Empty,
            attempt.RetirementVerified)).ToArray();

    internal static KsProcgenSavedThemeGenerationResult ProjectResult(KsProcgenOwnedNativeSearchResult searched)
    {
        var status = searched.Status switch
        {
            KsProcgenSourceSearchStatus.Initialized => KsProcgenOwnedStageStatus.InitializedPreview,
            KsProcgenSourceSearchStatus.Cancelled => KsProcgenOwnedStageStatus.Cancelled,
            KsProcgenSourceSearchStatus.EngineFailure => KsProcgenOwnedStageStatus.EngineFailure,
            KsProcgenSourceSearchStatus.InvalidInput => KsProcgenOwnedStageStatus.InvalidInput,
            KsProcgenSourceSearchStatus.AttemptLimit => KsProcgenOwnedStageStatus.BudgetExceeded,
            _ => searched.StageResult?.Status ?? KsProcgenOwnedStageStatus.Rejected,
        };
        var generation = new KsProcgenOwnedStageResult(status, searched.Issue ??
            (status == KsProcgenOwnedStageStatus.InitializedPreview ? null :
                new("SavedThemeSearch" + searched.Status, "The bounded native search did not retain an initialized scene.")),
            searched.Stage, searched.StageResult?.Proposal) { PendingCleanup = searched.PendingCleanup };
        return new(generation, searched.CleanupIssue)
        {
            SearchStatus = searched.Status.ToString(),
            Attempts = Array.AsReadOnly(ProjectAttempts(searched.AttemptReports)),
        };
    }
}
