using System.Linq;
using System.Threading;
using Content.Server.Administration.Managers;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Server-owned job identity and exclusive custody of a stage awaiting native atmosphere evidence.</summary>
internal sealed class KsProcgenSavedThemeJob(object owner, object principal, string key,
    KsProcgenRequestSnapshot request, Action changed, TimeSpan created)
{
    internal readonly object Owner = owner;
    internal readonly object Principal = principal;
    internal readonly string Key = key;
    internal readonly KsProcgenRequestSnapshot Request = request;
    internal readonly Action Changed = changed;
    internal readonly TimeSpan Created = created;
    internal readonly CancellationTokenSource Cancellation = new();
    internal KsProcgenThemeJobPhase Phase = KsProcgenThemeJobPhase.Queued;
    internal KsProcgenProject? Project;
    internal KsProcgenPrototypeManifest? Definitions;
    internal IEnumerator<KsProcgenOwnedNativeSearchProgress>? Search;
    internal KsProcgenSavedThemeGenerationResult? Result;
    internal KsProcgenSavedThemeGenerationResult? AtmosphereCandidate;
    internal KsProcgenOwnedStageSystem.StandaloneAtmosphereTrial? AtmosphereTrial;
    internal KsProcgenThemeSceneAttempt[] Attempts = [];
    internal bool Stepping;
    internal bool Abandoned;
    internal bool Released;
    internal bool TimedOut;
}

/// <summary>Cooperative server-thread scheduling; one capture phase or native attempt per Update.</summary>
public sealed partial class KsProcgenSavedThemeJobSystem : EntitySystem
{
    [Dependency] private KsProcgenSavedThemeGenerationSystem _generation = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenOwnedStageSystem _stages = default!;
    [Dependency] private KsProcgenProvisionalCleanupSystem _provisional = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IAdminManager _admins = default!;
    private const int MaximumJobs = 4;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private readonly List<KsProcgenSavedThemeJob> _jobs = new();
    private int _next;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    internal bool TryStart(object owner, object principal, string key, KsProcgenRequest request, Action changed,
        out KsProcgenSavedThemeJob? job, out KsProcgenIssue? issue)
    {
        job = null; issue = null;
        if (owner == null || principal == null || changed == null || _jobs.Count >= MaximumJobs ||
            _jobs.Any(candidate => ReferenceEquals(candidate.Owner, owner) || ReferenceEquals(candidate.Principal, principal)))
        { issue = new("SavedThemeJobQueueFull", "At most four jobs and one per player may be retained."); return false; }
        if (string.IsNullOrWhiteSpace(key) || key.Length > 64 || request == null || request.Mode != KsProcgenMode.Procedural)
        { issue = new("InvalidSavedThemeJob", "A saved style and procedural request are required."); return false; }
        if (!KsProcgenRequestSnapshot.TryCapture(ProtoMan, request, out var snapshot, out issue)) return false;
        job = new(owner, principal, key, snapshot!, changed, _timing.RealTime);
        _jobs.Add(job);
        return true;
    }

    internal bool Cancel(object owner, KsProcgenSavedThemeJob job)
    {
        if (!Owns(owner, job) || job.Result != null) return false;
        job.Cancellation.Cancel();
        return true;
    }

    internal bool Take(object owner, KsProcgenSavedThemeJob job, out KsProcgenSavedThemeGenerationResult? result)
    {
        result = null;
        if (!Owns(owner, job) || job.Stepping || job.Result == null || job.Abandoned) return false;
        result = job.Result;
        Remove(job);
        return true;
    }

    internal void Abandon(object owner, KsProcgenSavedThemeJob job)
    {
        if (!Owns(owner, job)) return;
        job.Abandoned = true;
        job.Cancellation.Cancel();
        if (!job.Stepping && !_operations.Active) Release(job);
    }

    private bool Owns(object owner, KsProcgenSavedThemeJob job) =>
        ReferenceEquals(job.Owner, owner) && _jobs.Contains(job);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        // Native callbacks may be inside a different procgen transaction. Never nest operations.
        if (_operations.Active || _jobs.Count == 0) return;
        foreach (var job in _jobs.Where(job => job.Principal is ICommonSession session &&
                     (session.Status == SessionStatus.Disconnected || !_admins.HasAdminFlag(session, AdminFlags.Mapping))).ToArray())
        {
            Abandon(job.Owner, job);
            if (job.Released)
                Notify(job);
        }
        foreach (var expired in _jobs.Where(job => _timing.RealTime - job.Created >= Lifetime).ToArray())
        {
            expired.TimedOut = true;
            expired.Cancellation.Cancel();
            if (expired.Result != null) expired.Abandoned = true;
        }
        foreach (var observing in _jobs.Where(job => !job.Abandoned && job.AtmosphereTrial != null).ToArray())
        {
            if (!observing.Released && AdvanceAtmosphere(observing))
                Notify(observing);
        }
        var count = _jobs.Count;
        for (var visited = 0; visited < count && _jobs.Count != 0; visited++)
        {
            _next %= _jobs.Count;
            var job = _jobs[_next];
            _next = (_next + 1) % _jobs.Count;
            if (job.Abandoned) { Release(job); Notify(job); return; }
            if (job.Result != null || job.AtmosphereTrial != null) continue;
            job.Stepping = true;
            try { Advance(job); }
            catch (OperationCanceledException) when (job.Cancellation.IsCancellationRequested)
            {
                job.Result = KsProcgenSavedThemeGenerationSystem.Failure(
                    job.TimedOut ? KsProcgenOwnedStageStatus.BudgetExceeded : KsProcgenOwnedStageStatus.Cancelled,
                    job.TimedOut ? "SavedThemeJobDeadline" : "SavedThemeJobCancelled") with
                    { SearchStatus = job.TimedOut ? "TimedOut" : "Cancelled", Attempts = Array.AsReadOnly(job.Attempts) };
            }
            catch (Exception exception)
            {
                Log.Debug($"Saved-theme job failed: {exception}");
                var captured = job.Result;
                var failure = KsProcgenSavedThemeGenerationSystem.Failure(KsProcgenOwnedStageStatus.EngineFailure, "SavedThemeJobFailure");
                job.Result = failure with
                {
                    Generation = failure.Generation with
                    {
                        Stage = captured?.Generation.Stage, Proposal = captured?.Generation.Proposal,
                        PendingCleanup = captured?.Generation.PendingCleanup,
                    },
                    CleanupIssue = captured?.CleanupIssue,
                    SearchStatus = "EngineFailure", Attempts = Array.AsReadOnly(job.Attempts),
                };
            }
            finally { job.Stepping = false; }
            if (job.Abandoned) { Release(job); Notify(job); return; }
            Notify(job);
            return;
        }
    }

    private void Advance(KsProcgenSavedThemeJob job)
    {
        job.Cancellation.Token.ThrowIfCancellationRequested();
        switch (job.Phase)
        {
            case KsProcgenThemeJobPhase.Queued:
                job.Result = _generation.CaptureProject(job.Key, job.Request.CopyRequest(), out job.Project, job.Cancellation.Token);
                job.Phase = KsProcgenThemeJobPhase.Definitions;
                break;
            case KsProcgenThemeJobPhase.Definitions:
                job.Result = _generation.CaptureDefinitions(job.Project!, out job.Definitions, job.Cancellation.Token);
                if (job.Result == null) job.Search = _generation.BeginSearch(job.Project!, job.Definitions!, job.Cancellation.Token);
                job.Phase = KsProcgenThemeJobPhase.Searching;
                break;
            case KsProcgenThemeJobPhase.Searching:
                if (!job.Search!.MoveNext()) throw new InvalidOperationException("Native search ended without a result.");
                var step = job.Search.Current;
                // Capture a terminal native result before diagnostic projection can fail. The job
                // keeps ownership until Take transfers it or Release retires it.
                if (step.Result != null)
                    job.Result = new(new(step.Result.Status == KsProcgenSourceSearchStatus.Initialized
                            ? KsProcgenOwnedStageStatus.InitializedPreview : KsProcgenOwnedStageStatus.Rejected,
                        step.Result.Issue, step.Result.Stage, step.Result.StageResult?.Proposal)
                        { PendingCleanup = step.Result.PendingCleanup }, step.Result.CleanupIssue);
                job.Attempts = KsProcgenSavedThemeGenerationSystem.ProjectAttempts(step.AttemptReports);
                if (step.Result != null)
                {
                    job.Result = KsProcgenSavedThemeGenerationSystem.ProjectResult(step.Result);
                    if (job.Result.Initialized)
                        BeginAtmosphere(job);
                }
                break;
            default: throw new InvalidOperationException("Unknown saved-theme job phase.");
        }
    }

    private void BeginAtmosphere(KsProcgenSavedThemeJob job)
    {
        var candidate = job.Result!;
        job.AtmosphereCandidate = candidate;
        job.Result = null;
        try
        {
            var issue = _stages.BeginAtmosphereTrial(candidate.Generation.Stage!, _timing.CurTick, out job.AtmosphereTrial);
            if (issue != null || job.AtmosphereTrial == null)
            {
                FinishAtmosphere(job, issue);
                return;
            }
            job.Phase = KsProcgenThemeJobPhase.ObservingAtmosphere;
            if (job.Attempts.Length != 0)
                job.Attempts[^1] = job.Attempts[^1] with { Phase = "Atmosphere" };
        }
        catch (Exception exception)
        {
            Log.Debug($"Could not begin standalone atmosphere observation: {exception}");
            FinishAtmosphere(job, "OwnedGasObservationStartFailed");
        }
    }

    private bool AdvanceAtmosphere(KsProcgenSavedThemeJob job)
    {
        job.Stepping = true;
        try
        {
            if (job.Cancellation.IsCancellationRequested)
                FinishAtmosphere(job, job.TimedOut ? "SavedThemeJobDeadline" : "SavedThemeJobCancelled");
            else
            {
                var issue = _stages.ObserveAtmosphereTrial(job.AtmosphereTrial!, _timing.CurTick, out var complete);
                if (!complete)
                    return false;
                FinishAtmosphere(job, issue);
            }
        }
        catch (Exception exception)
        {
            Log.Debug($"Standalone atmosphere observation failed: {exception}");
            FinishAtmosphere(job, "OwnedGasObservationFailed");
        }
        finally { job.Stepping = false; }
        return true;
    }

    private void FinishAtmosphere(KsProcgenSavedThemeJob job, string? code)
    {
        var candidate = job.AtmosphereCandidate!;
        var stage = candidate.Generation.Stage!;
        job.AtmosphereTrial = null;
        job.AtmosphereCandidate = null;
        if (code == null)
        {
            job.Attempts = candidate.Attempts.ToArray();
            job.Result = candidate with { Atmosphere = stage.AtmosphereObservation };
            return;
        }

        KsProcgenIssue? cleanupIssue = null;
        var retired = false;
        try
        {
            _stages.EndAtmosphereTrial(stage);
            retired = _stages.Discard(stage, out cleanupIssue, chargeSearchWork: true);
        }
        catch (Exception exception)
        {
            Log.Debug($"Standalone atmosphere retirement failed: {exception}");
            cleanupIssue = new("OwnedGasObservationCleanupFailed", "Captured scene recovery remains registered.");
        }
        var status = job.TimedOut ? KsProcgenOwnedStageStatus.BudgetExceeded : job.Cancellation.IsCancellationRequested
            ? KsProcgenOwnedStageStatus.Cancelled : KsProcgenOwnedStageStatus.Rejected;
        if (job.Attempts.Length != 0)
            job.Attempts[^1] = job.Attempts[^1] with { Phase = "Atmosphere", IssueCode = code, RetirementVerified = retired };
        job.Result = candidate with
        {
            Generation = candidate.Generation with
            {
                Status = status, Stage = retired ? null : stage,
                Issue = new(code, "The standalone atmosphere observation did not certify the candidate."),
            },
            CleanupIssue = cleanupIssue,
            SearchStatus = status.ToString(),
            Attempts = Array.AsReadOnly(job.Attempts),
            Atmosphere = stage.AtmosphereObservation,
        };
    }

    private void Notify(KsProcgenSavedThemeJob job)
    {
        try { job.Changed(); }
        catch (Exception exception)
        {
            Log.Warning($"Saved-theme job recipient failed: {exception.Message}");
            Abandon(job.Owner, job);
        }
    }

    private void Remove(KsProcgenSavedThemeJob job)
    {
        _jobs.Remove(job);
        job.Released = true;
        job.Search?.Dispose();
        job.Cancellation.Dispose();
    }

    private void Release(KsProcgenSavedThemeJob job)
    {
        if (job.AtmosphereCandidate != null)
            FinishAtmosphere(job, "SavedThemeJobAbandoned");
        var stage = job.Result?.Generation.Stage;
        var pending = job.Result?.Generation.PendingCleanup;
        KsProcgenIssue? cleanupIssue = null;
        try
        {
            if (stage != null)
            {
                if (_stages.Discard(stage, out cleanupIssue, chargeSearchWork: false)) stage = null;
                else Log.Warning($"Abandoned saved-theme scene needs recovery: {cleanupIssue?.Code}");
            }
        }
        catch (Exception exception)
        {
            Log.Warning($"Abandoned saved-theme scene cleanup failed: {exception.Message}");
            cleanupIssue = new("SavedThemeJobSceneCleanupFailure", "Captured stage recovery remains registered.");
        }
        try
        {
            if (pending != null)
            {
                if (_provisional.Discard(pending, out var issue, chargeSearchWork: false)) pending = null;
                else
                {
                    cleanupIssue ??= issue;
                    Log.Warning($"Abandoned saved-theme allocation needs recovery: {issue?.Code}");
                }
            }
        }
        catch (Exception exception)
        {
            Log.Warning($"Abandoned saved-theme allocation cleanup failed: {exception.Message}");
            cleanupIssue ??= new("SavedThemeJobAllocationCleanupFailure", "Captured allocation recovery remains registered.");
        }
        if (job.Result is { } original)
            job.Result = original with
            {
                Generation = original.Generation with
                {
                    Status = original.Initialized ? KsProcgenOwnedStageStatus.Cancelled : original.Generation.Status,
                    Issue = original.Generation.Issue ?? new("SavedThemeJobAbandoned", "The job was abandoned; retirement is reported separately."),
                    Stage = stage, PendingCleanup = pending,
                },
                CleanupIssue = cleanupIssue,
                SearchStatus = original.Initialized ? "Abandoned" : original.SearchStatus,
            };
        Remove(job);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        foreach (var job in _jobs.ToArray())
        {
            Abandon(job.Owner, job);
            if (job.Released) Notify(job);
        }
    }

    public override void Shutdown()
    {
        foreach (var job in _jobs.ToArray()) Abandon(job.Owner, job);
        base.Shutdown();
    }
}
