using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostedAttempt(int CandidateOrdinal, string? IssueCode, int Allocations, int ImageCharacters, int ReferenceNodes);
internal sealed record KsProcgenHostedSearchResult(KsProcgenHostedDraft? Draft,
    KsProcgenHostedStageObservations? Observations, KsProcgenIssue? Issue, IReadOnlyList<KsProcgenHostedAttempt> Attempts,
    KsProcgenSourceWorkLedger? NativeWork = null);

internal sealed record KsProcgenHostedSearchStep(KsProcgenHostedAttempt? Attempt, KsProcgenHostedSearchResult? Result);

public sealed partial class KsProcgenOwnedStageSystem
{
    private const int HostedImageCharacterLimit = 67_108_864;
    private const int HostedReferenceNodeLimit = 1_048_576;

    internal KsProcgenHostedSearchResult SearchHostedDraft(KsProcgenAreaBlob blob, int seed, KsProcgenHostSnapshot host,
        KsProcgenHostGridImage image, string hostKey, ulong paintHash, EntityUid? actor = null,
        int maximumAttempts = 4, int maximumAllocations = 1024, CancellationToken cancellationToken = default,
        int maximumImageCharacters = HostedImageCharacterLimit)
    {
        foreach (var step in SearchHostedDraftSteps(blob, seed, host, image, hostKey, paintHash, actor,
                     maximumAttempts, maximumAllocations, cancellationToken, maximumImageCharacters: maximumImageCharacters))
            if (step.Result != null)
                return step.Result;
        throw new InvalidOperationException("Hosted search ended without a terminal result.");
    }

    /// <summary>Each step completes and retires at most one detached native attempt.</summary>
    internal IEnumerable<KsProcgenHostedSearchStep> SearchHostedDraftSteps(KsProcgenAreaBlob blob, int seed,
        KsProcgenHostSnapshot host, KsProcgenHostGridImage image, string hostKey, ulong paintHash,
        EntityUid? actor = null, int maximumAttempts = 4, int maximumAllocations = 1024,
        CancellationToken cancellationToken = default, KsProcgenThemeCatalog? frozenContent = null,
        int maximumImageCharacters = HostedImageCharacterLimit)
    {
        var reports = new List<KsProcgenHostedAttempt>();
        KsProcgenHostedSearchResult Result(KsProcgenIssue? issue, KsProcgenHostedDraft? draft = null,
            KsProcgenHostedStageObservations? observations = null, KsProcgenSourceWorkLedger? work = null) =>
            new(draft, observations, issue, reports.AsReadOnly(), work);
        KsProcgenHostedSearchResult Cancelled() =>
            Result(new("HostRoundTripCancelled", "Hosted draft search was cancelled."));

        if (cancellationToken.IsCancellationRequested)
        {
            yield return new(null, Cancelled());
            yield break;
        }
        if (maximumAttempts is < 1 or > 16 || maximumAllocations is < 2 or > 4096 ||
            !KsProcgenSourceWorkLedger.TryCreate(new()
            {
                MaximumImageCharacters = maximumImageCharacters,
                MaximumReferenceReadbackWork = HostedReferenceNodeLimit,
            }, maximumAllocations, out var nativeWork,
                maximumHostedPowerScenarioWork: KsProcgenPowerScenarioOptions.DefaultMaximumWork))
        {
            yield return new(null, Result(new("InvalidHostedSearchBudget", "Hosted search needs bounded attempt and allocation allowances.")));
            yield break;
        }

        var content = frozenContent;
        if (content == null && !KsProcgenThemeCatalog.TryCapture(ProtoMan, HostedThemeId(blob), out content, out var captureIssue))
        {
            yield return new(null, Result(captureIssue));
            yield break;
        }

        var planning = new KsProcgenGeneratedPlanningWork(blob.CreateOwnedBudgets(), new());
        var request = blob.CreateRequest(seed);
        for (var ordinal = 0; ordinal < maximumAttempts; ordinal++)
        {
            var exits = AdvanceCandidate(ordinal, out var report);
            if (exits == null && ordinal + 1 == maximumAttempts)
                exits = Result(new("HostedCandidatesExhausted", "All attempted hosted candidates failed native validation."));
            yield return new(report, exits);
            if (exits != null)
                yield break;
        }

        KsProcgenHostedSearchResult? AdvanceCandidate(int ordinal, out KsProcgenHostedAttempt? report)
        {
            report = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var before = nativeWork!.Used(KsProcgenSourceWorkKind.Allocations);
                var priorCharacters = nativeWork.Used(KsProcgenSourceWorkKind.ImageCharacters);
                var priorReferences = nativeWork.Used(KsProcgenSourceWorkKind.ReferenceReadback);
                var prepared = TryBuildHostedDraft(blob, seed, host, out var draft, out var issue,
                    cancellationToken, ordinal, planning, content);
                KsProcgenHostedStageObservations? observations = null;
                if (prepared && TryRoundTripHostedGrid(request, host, image, hostKey, paintHash, out issue,
                        out observations, draft, actor, cancellationToken, nativeWork, planning))
                {
                    var code = HostedObservationBudget(observations!) ?? HostedCandidateConflict(observations!);
                    if (code != null)
                        issue = new(code, "The detached candidate did not meet the hosted validation contract.");
                }

                if (issue == null && nativeWork.AllocationOverrun)
                    issue = new("HostedSearchAllocationOverrun", "Native callbacks exceeded the hosted search allocation allowance.");
                report = new(ordinal, issue?.Code, nativeWork.Used(KsProcgenSourceWorkKind.Allocations) - before,
                    nativeWork.Used(KsProcgenSourceWorkKind.ImageCharacters) - priorCharacters,
                    nativeWork.Used(KsProcgenSourceWorkKind.ReferenceReadback) - priorReferences);
                reports.Add(report);
                cancellationToken.ThrowIfCancellationRequested();
                if (issue == null)
                    return Result(null, draft, observations, nativeWork);
                return nativeWork.AllocationOverrun || !KsProcgenNativeRetryPolicy.HostedCandidateConflict(issue.Code)
                    ? Result(issue) : null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Cancelled();
            }
        }
    }

    private static string? HostedObservationBudget(KsProcgenHostedStageObservations observations)
    {
        if (observations.ActorAccess is { Status: KsProcgenRoomFixtureStatus.BudgetExceeded } actor)
            return actor.Reason;
        if (observations.Access.IssueCode == "EntranceSceneExpansionBudget")
            return observations.Access.IssueCode;
        if (observations.Atmosphere.IssueCode == "HostedGasDomainBudget")
            return observations.Atmosphere.IssueCode;
        if (observations.Lighting?.IssueCode == "HostedLightSampleBudget")
            return observations.Lighting.IssueCode;
        return observations.Electrical?.IssueCode is "HostedElectricalWorkBudget" or "HostedPowerScenarioBudget"
            ? observations.Electrical.IssueCode : null;
    }

    private static string? HostedCandidateConflict(KsProcgenHostedStageObservations observations)
    {
        if (KsProcgenNativeRetryPolicy.HostedCandidateConflict(observations.Atmosphere.IssueCode))
            return observations.Atmosphere.IssueCode;
        if (KsProcgenNativeRetryPolicy.HostedCandidateConflict(observations.Access.IssueCode))
            return observations.Access.IssueCode;
        return KsProcgenNativeRetryPolicy.HostedCandidateConflict(observations.ActorAccess?.Reason)
            ? observations.ActorAccess?.Reason : null;
    }
}
