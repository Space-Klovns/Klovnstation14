using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Server.Administration.Managers;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Procedural;
using Content.Shared.Administration;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking;
using Content.Shared.Light.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural;

internal sealed class KsProcgenHostedPowerTrial(EntityUid? source)
{
    public EntityUid? Source { get; } = source;
    public KsProcgenHostedPowerScene? Scene { get; set; }
}

internal sealed record KsProcgenHostedPowerScene(MapId MapId, EntityUid Map, EntityUid Grid, string RequestId,
    IReadOnlyList<EntityUid> Members, IReadOnlyList<KsProcgenLivePowerTarget> Targets, int StartupTicks, int ObservationTicks,
    Func<KsProcgenIssue?>? RecheckSource = null, KsProcgenHostedStageIdentity? Identity = null, KsProcgenHostFrame? SourceFrame = null,
    Func<KsProcgenHostedLightingObservation>? MeasureLighting = null, IReadOnlySet<EntityUid>? PoweredFixtures = null,
    KsProcgenHostedDoorPlan? DoorPlan = null, KsProcgenAtmosphereObservationPlan? GasPlan = null);

internal sealed record KsProcgenHostedPowerResult(KsProcgenHostedStageIdentity? Identity,
    KsProcgenLivePowerResult? Observation, string? IssueCode, KsProcgenHostedLightingWindow? Lighting = null,
    IReadOnlyList<KsProcgenHostedDoorTraversalObservation>? Doors = null, KsProcgenAtmosphereObservation? Gas = null)
{
    internal int LoadsMet => Observation?.Deliveries.Count(delivery => delivery.UnmetSamples == 0) ?? 0;
    internal int SourceBackedLoads => Observation?.Deliveries.Count(delivery =>
        delivery.UnmetSamples == 0 && delivery.SourceWindow?.SourceSustained == true) ?? 0;
}

internal sealed record KsProcgenHostedLightingWindow(KsProcgenHostedLightingObservation Latest,
    int Samples, int SamplesMeetingTargets, string? IssueCode);

/// <summary>Runs one explicitly requested native power trial on a disposable hosted copy.</summary>
public sealed partial class KsProcgenHostedPowerRunSystem : EntitySystem
{
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private KsProcgenLivePowerSystem _watch = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenOwnedStageSystem _stages = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenProvisionalCleanupSystem _cleanup = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transforms = default!;
    [Dependency] private KsProcgenRoomFixtureSystem _fixtures = default!;
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private IGameTiming _timing = default!;

    private sealed record Run(ICommonSession? Player, object? Owner, KsProcgenHostedPowerScene Scene,
        Action<KsProcgenHostedPowerResult> Report, CancellationToken Cancellation)
    {
        public readonly HashSet<EntityUid> RuntimeEffects = new();
        public KsProcgenHostedLightingObservation? LatestLighting;
        public int LightingSamples;
        public int LightingSamplesMeetingTargets;
        public string? LightingMeasurementFailure;
        public KsProcgenLivePowerResult? Power;
        public GameTick StartedAt;
        public KsProcgenAtmosphereObservationRun? GasRun;
        public KsProcgenAtmosphereObservation? Gas = Scene.GasPlan is { PreparationIssue: { } issue } gas
            ? new(gas.RequiredTicks, 0, 0, issue) : null;
        public KsProcgenRoomFixtureSystem.HostedDoorProbe? ActiveDoor;
        public readonly List<KsProcgenHostedDoorTraversalObservation> DoorObservations = new();
    }

    private Run? _run;
    private readonly List<KsProcgenHostedPowerScene> _pending = new();

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(PowerNetSystem));
        UpdatesAfter.Add(typeof(AtmosphereSystem));
        UpdatesBefore.Add(typeof(KsProcgenLivePowerSystem));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Stop("HostedPowerTrialRestarted"));
    }

    internal bool TryStart(ICommonSession? owner, KsProcgenHostedPowerTrial trial,
        Action<KsProcgenHostedPowerResult> report, out string? issue, CancellationToken cancellation = default,
        object? jobOwner = null)
    {
        if (trial.Scene is not { } scene)
        {
            issue = "HostedPowerTrialNoScene";
            return false;
        }
        trial.Scene = null;

        if (_run != null || !_operations.TryEnter(this))
        {
            DiscardPrepared(scene);
            issue = "HostedPowerTrialBusy";
            return false;
        }

        var started = false;
        var scopedPressure = false;
        try
        {
            if (!CanInspect(owner) || cancellation.IsCancellationRequested)
                issue = "HostedPowerTrialCancelled";
            else if (!SourceStayedPaused(scene))
                issue = "HostedPowerTrialSourceUnpaused";
            else if (!MatchesMap(scene, paused: true))
                issue = "HostedPowerTrialSceneDrift";
            else if (CheckMembers(scene) is { } membershipIssue)
                issue = membershipIssue;
            else if (scene.SourceFrame != null && !(scopedPressure = _atmosphere.KsBeginDetachedPressureTrial(scene.Grid, scene.Map)))
                issue = "HostedGasTrialScopeUnavailable";
            else
            {
                var run = new Run(owner, jobOwner, scene, report, cancellation) { StartedAt = _timing.CurTick };
                _maps.SetPaused(scene.MapId, false);
                if (MatchesMap(scene, paused: false) && CheckMembers(scene) == null &&
                    (scene.Targets.Count == 0 ? scene.GasPlan != null :
                        _watch.TryStart(owner, scene.Grid, scene.Targets, scene.StartupTicks, scene.ObservationTicks,
                            observation => FinishPower(run, observation), out _, jobOwner: run,
                            onSample: scene.MeasureLighting is { } measure ? () => SampleLighting(run, measure) : null)))
                {
                    _run = run;
                    started = true;
                    issue = null;
                    return true;
                }
                issue = "HostedPowerTrialStartFailed";
            }
        }
        catch (Exception exception)
        {
            Log.Debug($"Hosted power trial startup failed: {exception}");
            issue = "HostedPowerTrialStartFailed";
        }
        finally
        {
            _operations.Exit(this);
            if (!started)
            {
                if (scopedPressure)
                    _atmosphere.KsEndDetachedPressureTrial(scene.Grid);
                DiscardPrepared(scene);
            }
        }
        return false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_operations.Active && _pending.Count != 0)
        {
            var first = _pending[0];
            _pending.RemoveAt(0);
            DiscardPrepared(first);
        }
        if (_run is not { } run)
            return;
        if (!CanInspect(run.Player) || run.Cancellation.IsCancellationRequested)
            Stop("HostedPowerTrialCancelled");
        else if (!SourceStayedPaused(run.Scene))
            Stop("HostedPowerTrialSourceUnpaused");
        else if (!MatchesMap(run.Scene, paused: false))
            Stop("HostedPowerTrialSceneDrift");
        else if (CheckMembers(run.Scene, run.RuntimeEffects) is { } memberIssue)
            Stop(memberIssue);
        else
        {
            if (run.Scene.GasPlan is { } gas && run.Gas == null)
                SampleGas(run, gas);
            if (run.Scene.Targets.Count != 0 && run.Power == null || run.Scene.GasPlan != null && run.Gas == null)
                return;
            if (run.Scene.DoorPlan is { } plan)
                SampleDoor(run, plan);
            else
                Complete(run, run.Power, null);
        }
    }

    private void FinishPower(Run run, KsProcgenLivePowerResult observation)
    {
        if (observation.IssueCode != null || run.Scene.DoorPlan == null && (run.Scene.GasPlan == null || run.Gas != null))
            Complete(run, observation, observation.IssueCode);
        else
            run.Power = observation;
    }

    private void SampleGas(Run run, KsProcgenAtmosphereObservationPlan plan)
    {
        try
        {
            run.GasRun ??= new(plan, run.StartedAt);
            run.Gas = run.GasRun.Observe(_timing.CurTick);
        }
        catch (Exception exception)
        {
            Log.Debug($"Hosted atmosphere observation failed: {exception}");
            run.Gas = new(plan.RequiredTicks, (int) (_timing.CurTick.Value - run.StartedAt.Value),
                run.GasRun?.VerifiedCycles ?? 0, "HostedGasObservationFailed", plan.DomainSampler?.Snapshot());
        }
    }

    private void SampleDoor(Run run, KsProcgenHostedDoorPlan plan)
    {
        try
        {
            var lane = plan.Lanes[run.DoorObservations.Count];
            if (run.ActiveDoor == null)
            {
                // Position only between independent lane witnesses. Traversal itself uses native physics.
                _transforms.SetCoordinates(plan.Actor, KsProcgenOwnedStageSystem.DoorProbeCoordinates(run.Scene.Grid, lane.Inside));
                if (!_fixtures.TryPrepareHostedDoorProbe(run.Scene, lane.Door, plan.Actor, lane.Inside, lane.Threshold,
                        lane.Outside, out run.ActiveDoor))
                {
                    Record(new(lane.Threshold, 0, "HostedDoorProbeFrameInvalid", lane.PortId));
                    return;
                }
            }

            if (_fixtures.SampleHostedDoorProbe(run.ActiveDoor!) is { } result)
                Record(result with { PortId = lane.PortId });
        }
        catch (Exception exception)
        {
            Log.Debug($"Hosted door traversal failed: {exception}");
            Stop("HostedDoorProbeFailed");
        }

        void Record(KsProcgenHostedDoorTraversalObservation observation)
        {
            run.ActiveDoor = null;
            run.DoorObservations.Add(observation);
            // Admit any native door sound started on the terminal tick before handing off the scene.
            if (CheckMembers(run.Scene, run.RuntimeEffects) is { } memberIssue)
                Stop(memberIssue);
            else if (run.DoorObservations.Count == plan.Lanes.Count)
                Complete(run, run.Power, null);
        }
    }

    internal bool HasRunFor(ICommonSession? player) => _run is { } run && ReferenceEquals(run.Player, player);

    internal bool Cancel(ICommonSession? player, object? owner = null, bool notify = true)
    {
        if (_run is not { } run || !ReferenceEquals(run.Player, player) ||
            (owner != null && !ReferenceEquals(run.Owner, owner)))
            return false;
        Stop("HostedPowerTrialCancelled", notify);
        return true;
    }

    private void Stop(string issue, bool notify = true)
    {
        if (_run is not { } run)
            return;
        _watch.Cancel(run.Player, run);
        Complete(run, null, issue, notify);
    }

    private void SampleLighting(Run run, Func<KsProcgenHostedLightingObservation> measure)
    {
        if (run.LightingMeasurementFailure != null)
            return;

        KsProcgenHostedLightingObservation lighting;
        try
        {
            // The power watch calls this on the same tick, after native consumer updates.
            lighting = measure();
        }
        catch (Exception exception)
        {
            Log.Debug($"Hosted trial lighting measurement failed: {exception}");
            lighting = new(0, 0, 0, 0, 0, 0, "HostedTrialLightingMeasurementFailed", []);
        }

        if (lighting.IssueCode is not (null or "HostedLightingCoverageShortfall"))
        {
            run.LightingMeasurementFailure = lighting.IssueCode;
            run.LatestLighting ??= lighting;
            return;
        }

        run.LatestLighting = lighting;
        run.LightingSamples++;
        if (lighting.IssueCode == null && lighting.EmittingPoweredFixtures == lighting.PoweredFixtureCount)
            run.LightingSamplesMeetingTargets++;
    }

    private void Complete(Run run, KsProcgenLivePowerResult? observation, string? issue, bool notify = true)
    {
        if (!ReferenceEquals(run, _run))
            return;
        _run = null;
        if (run.Scene.SourceFrame != null)
            _atmosphere.KsEndDetachedPressureTrial(run.Scene.Grid);

        var retire = run.RuntimeEffects.Count == 0 ? run.Scene :
            run.Scene with { Members = run.Scene.Members.Concat(run.RuntimeEffects).ToArray() };
        if (!DiscardPrepared(retire))
            issue = "HostedPowerTrialCleanupPending";
        if (!notify || !CanInspect(run.Player))
            return;
        if (issue == null)
        {
            try
            {
                issue = run.Scene.RecheckSource?.Invoke()?.Code;
            }
            catch (Exception exception)
            {
                Log.Debug($"Hosted power trial source verification failed: {exception}");
                issue = "HostedPowerTrialSourceVerificationFailed";
            }
        }
        try
        {
            var lighting = issue == null && run.LatestLighting is { } latest
                ? new KsProcgenHostedLightingWindow(latest, run.LightingSamples, run.LightingSamplesMeetingTargets,
                    run.LightingMeasurementFailure ?? latest.IssueCode)
                : null;
            var doors = issue == null && run.DoorObservations.Count > 0 ? run.DoorObservations.AsReadOnly() : null;
            run.Report(new(run.Scene.Identity, issue == null ? observation : null, issue, lighting, doors, issue == null ? run.Gas : null));
        }
        catch (Exception exception)
        {
            Log.Debug($"Hosted power trial recipient failed: {exception}");
        }
    }

    internal bool DiscardPrepared(KsProcgenHostedPowerScene scene)
    {
        if (!_operations.TryEnter(this))
        {
            // Activation is opt-in. An inactive clone remains paused until its original cleanup can run.
            _pending.Add(scene);
            if (MatchesMap(scene, paused: false))
                _maps.SetPaused(scene.MapId, true);
            return false;
        }
        try
        {
            return _cleanup.RecoverFailed(_stages, scene.MapId, scene.Map, scene.Members, null, scene.RequestId) == null;
        }
        finally
        {
            _operations.Exit(this);
        }
    }

    private string? CheckMembers(KsProcgenHostedPowerScene scene, HashSet<EntityUid>? runtimeEffects = null)
    {
        const int maximumEffects = 64;
        var allowAudio = runtimeEffects != null &&
            (scene.PoweredFixtures is { Count: > 0 } || scene.DoorPlan is { Lanes.Count: > 0 });
        var issue = _ownership.InspectMapMembers(scene.Map, scene.Members,
            scene.Members.Count + (allowAudio ? maximumEffects : 0), "HostedPowerTrial", out var members, out _,
            admitTransientLeaf: allowAudio ? AdmitAudio : null);
        return issue ?? (members.Count == scene.Members.Count ? null : "HostedPowerTrialSceneDrift");

        bool AdmitAudio(EntityUid uid, TransformComponent transform)
        {
            if (transform.LocalPosition != Vector2.Zero ||
                !TryComp(uid, out MetaDataComponent? metadata) || metadata.EntityPrototype?.ID != "Audio" ||
                !TryComp(uid, out AudioComponent? audio) || audio.Global || audio.Params.Loop ||
                !HasComp<TimedDespawnComponent>(uid) || !AuthorizedSound(transform.ParentUid, audio.FileName) ||
                runtimeEffects!.Count >= maximumEffects && !runtimeEffects.Contains(uid))
            {
                Log.Info($"Rejected detached trial member {CompOrNull<MetaDataComponent>(uid)?.EntityPrototype?.ID}, " +
                    $"clip {CompOrNull<AudioComponent>(uid)?.FileName}, " +
                    $"parent {CompOrNull<MetaDataComponent>(transform.ParentUid)?.EntityPrototype?.ID} at {transform.LocalPosition}.");
                return false;
            }

            runtimeEffects.Add(uid);
            return true;
        }

        bool AuthorizedSound(EntityUid parent, string fileName)
        {
            if (scene.PoweredFixtures?.Contains(parent) == true && TryComp(parent, out PoweredLightComponent? fixture) &&
                Matches(fixture.TurnOnSound))
                return true;
            return scene.DoorPlan?.Lanes.Any(lane => lane.Door == parent) == true &&
                TryComp(parent, out DoorComponent? door) &&
                (Matches(door.OpenSound) || Matches(door.CloseSound) || Matches(door.DenySound));

            bool Matches(SoundSpecifier? sound) => sound is SoundPathSpecifier path && fileName == path.Path.ToString();
        }
    }

    private bool SourceStayedPaused(KsProcgenHostedPowerScene scene) =>
        scene.SourceFrame is not { } source || _maps.TryGetMap(source.MapId, out var map) &&
        map == source.Map && _maps.IsPaused(source.MapId);

    private bool MatchesMap(KsProcgenHostedPowerScene scene, bool paused) =>
        _maps.TryGetMap(scene.MapId, out var map) && map == scene.Map && _maps.IsInitialized(scene.MapId) &&
        _maps.IsPaused(scene.MapId) == paused;

    private bool CanInspect(ICommonSession? owner) => owner == null ||
        owner.Status != SessionStatus.Disconnected && _admins.HasAdminFlag(owner, AdminFlags.Mapping);

    public override void Shutdown()
    {
        Stop("HostedPowerTrialCancelled");
        foreach (var scene in _pending.ToArray())
        {
            _pending.Remove(scene);
            DiscardPrepared(scene);
        }
        base.Shutdown();
    }
}
