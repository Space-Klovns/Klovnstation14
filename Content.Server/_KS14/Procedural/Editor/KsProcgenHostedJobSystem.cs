using System.Linq;
using System.Threading;
using Content.Server.Administration.Managers;
using Content.Server.Power.Components;
using Content.Shared._KS14.Procedural;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Schedules a complete detached attempt at a time on the server thread.</summary>
public sealed partial class KsProcgenHostedJobSystem : EntitySystem
{
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private KsProcgenOwnedStageSystem _stages = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenHostedPowerRunSystem _power = default!;
    [Dependency] private SharedMapSystem _maps = default!;

    private const int MaximumJobs = 4;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private readonly List<Job> _jobs = new();

    private sealed record Job(ICommonSession? Player, object? Owner, CancellationTokenSource Cancellation,
        IEnumerator<KsProcgenHostedSearchStep> Search, Action<KsProcgenHostedSearchStep> Report, TimeSpan StartedAt)
    {
        internal bool Stepping;
        internal bool Abandoned;
        internal bool Restarted;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    internal bool TryStart(ICommonSession? player, KsProcgenAreaBlob blob, int seed, KsProcgenHostSnapshot host,
        KsProcgenHostGridImage image, string hostKey, ulong paintHash, EntityUid? actor,
        Action<KsProcgenHostedSearchStep> report, out KsProcgenIssue? issue, object? owner = null)
    {
        if (!CanInspect(player))
        {
            issue = new("HostedJobPermissionRequired", "The mapping permission is required to stage a hosted draft.");
            return false;
        }
        if (_jobs.Count >= MaximumJobs || _power.HasRunFor(player) || _jobs.Any(job => ReferenceEquals(job.Player, player)))
        {
            issue = new("HostedJobQueueFull", "There is one hosted job per mapper and a bounded server queue.");
            return false;
        }
        if (!KsProcgenThemeCatalog.TryCapture(ProtoMan, KsProcgenOwnedStageSystem.HostedThemeId(blob), out var content, out issue))
            return false;

        var cancellation = new CancellationTokenSource();
        var search = _stages.SearchHostedDraftSteps(blob, seed, host, image, hostKey, paintHash, actor,
            cancellationToken: cancellation.Token, frozenContent: content).GetEnumerator();
        _jobs.Add(new(player, owner, cancellation, search, report, _timing.RealTime));
        return true;
    }

    internal bool TryStartOperation(ICommonSession? player, KsProcgenAreaBlob blob, int seed, KsProcgenHostSnapshot host,
        KsProcgenHostGridImage image, string hostKey, ulong paintHash, EntityUid? source,
        Action<KsProcgenHostedSearchStep> reportStage, Action reportOperating, Action<KsProcgenHostedPowerResult> reportPower,
        out KsProcgenIssue? issue, object? owner = null)
    {
        if (!CanInspect(player))
        {
            issue = new("HostedJobPermissionRequired", "The mapping permission is required for a hosted power trial.");
            return false;
        }
        if (!_maps.IsPaused(host.Frame.MapId))
        {
            issue = new("HostedPowerTrialPausedElectricalHostRequired", "The source map must be paused during the trial.");
            return false;
        }
        if (source is { } generator &&
            (!image.SourceMembers.Values.Contains(generator) || !HasComp<PowerSupplierComponent>(generator)))
        {
            issue = new("HostedPowerTrialSourceNotInCapturedGrid", "Select a generator on the captured source grid.");
            return false;
        }

        return TryStart(player, blob, seed, host, image, hostKey, paintHash, null, OnStep, out issue, owner);

        void OnStep(KsProcgenHostedSearchStep step)
        {
            reportStage(step);
            if (step.Result is not { Draft: { } draft, Issue: null })
                return;

            var trial = new KsProcgenHostedPowerTrial(source);
            var started = false;
            string? failure;
            try
            {
                if (!_stages.TryRoundTripHostedGrid(blob.CreateRequest(seed), host, image, hostKey, paintHash,
                        out var replayIssue, out _, draft, nativeWork: step.Result.NativeWork, powerTrial: trial))
                    failure = replayIssue?.Code ?? "HostedPowerTrialStartFailed";
                else if (!_power.TryStart(player, trial, reportPower, out var startIssue, jobOwner: owner))
                    failure = startIssue ?? "HostedPowerTrialStartFailed";
                else
                {
                    started = true;
                    reportOperating();
                    return;
                }
            }
            catch (Exception exception)
            {
                if (trial.Scene is { } scene)
                    _power.DiscardPrepared(scene);
                if (started)
                    _power.Cancel(player, owner, notify: false);
                Log.Debug($"Hosted power handoff failed: {exception}");
                failure = "HostedPowerTrialStartFailed";
            }
            reportPower(new(null, null, failure));
        }
    }

    internal bool Cancel(ICommonSession? player, object? owner = null)
    {
        var job = _jobs.Find(candidate => ReferenceEquals(candidate.Player, player) &&
            (owner == null || ReferenceEquals(candidate.Owner, owner)));
        if (job == null)
            return _power.Cancel(player, owner);
        job.Cancellation.Cancel();
        return true;
    }

    internal void Abandon(ICommonSession? player, object owner)
    {
        var job = _jobs.Find(candidate => ReferenceEquals(candidate.Player, player) &&
            ReferenceEquals(candidate.Owner, owner));
        if (job == null)
        {
            _power.Cancel(player, owner, notify: false);
            return;
        }

        job.Restarted = false;
        Retire(job);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_operations.Active || _jobs.Count == 0)
            return;

        var job = _jobs[0];
        if (job.Stepping)
            return;
        if (!CanInspect(job.Player))
        {
            Remove(job);
            return;
        }

        KsProcgenHostedSearchStep step;
        job.Stepping = true;
        try
        {
            if (_timing.RealTime - job.StartedAt >= Lifetime)
            {
                job.Cancellation.Cancel();
                step = Failed("HostedJobDeadline", "Hosted staging exceeded its time allowance.");
            }
            else if (job.Search.MoveNext())
                step = job.Search.Current;
            else
                step = Failed("HostedJobFailure", "The search ended without a terminal result.");
        }
        catch (Exception exception)
        {
            Log.Debug($"Hosted job failed: {exception}");
            step = Failed("HostedJobFailure", "The hosted search failed.");
        }
        finally
        {
            job.Stepping = false;
        }

        if (job.Restarted)
            step = Restarted();

        var notify = (!job.Abandoned || job.Restarted) && CanInspect(job.Player);
        if (!notify || step.Result != null)
            Remove(job);
        else
        {
            _jobs.Remove(job);
            _jobs.Add(job);
        }

        if (notify)
            Notify(job, step);
    }

    private void Notify(Job job, KsProcgenHostedSearchStep step)
    {
        try
        {
            job.Report(step);
        }
        catch (Exception exception)
        {
            Log.Debug($"Hosted job recipient failed: {exception}");
            if (step.Result == null)
                Remove(job);
        }
    }

    private static KsProcgenHostedSearchStep Failed(string code, string message) =>
        new(null, new(null, null, new(code, message), []));

    private static KsProcgenHostedSearchStep Restarted() =>
        Failed("HostedJobRestarted", "The round restarted during hosted staging.");

    private bool CanInspect(ICommonSession? player) => player == null ||
        player.Status != SessionStatus.Disconnected && _admins.HasAdminFlag(player, AdminFlags.Mapping);

    private void Remove(Job job)
    {
        if (!_jobs.Remove(job))
            return;
        job.Search.Dispose();
        job.Cancellation.Dispose();
    }

    private void Retire(Job job)
    {
        job.Abandoned = true;
        job.Cancellation.Cancel();
        if (!job.Stepping)
            Remove(job);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        foreach (var job in _jobs.ToArray())
        {
            if (job.Abandoned)
                continue;

            job.Restarted = true;
            Retire(job);
            if (!job.Stepping && CanInspect(job.Player))
                Notify(job, Restarted());
        }
    }

    public override void Shutdown()
    {
        foreach (var job in _jobs.ToArray())
        {
            job.Restarted = false;
            Retire(job);
        }
        base.Shutdown();
    }
}
