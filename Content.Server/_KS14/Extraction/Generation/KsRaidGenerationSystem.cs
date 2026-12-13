using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.Extraction.Doors;
using Content.Server._KS14.Extraction.Dressing;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Security;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Procedural;
using Content.Server.Shuttles.Systems;
using Content.Shared._KS14.Procedural;
using Content.Shared.GameTicking;
using Content.Shared.Procedural;
using Content.Shared.Procedural.DungeonGenerators;
using Content.Shared.Tiles;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Server.GameObjects;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.CPUJob.JobQueues.Queues;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Makes raid maps in the background, one job a raid, and hands each finished map (or the failure) back to the
///         rule that asked for it.
/// </summary>
public sealed partial class KsRaidGenerationSystem : EntitySystem
{
    private const double JobTime = 0.002;

    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private DungeonSystem _dungeonSystem = default!;
    [Dependency] private ShuttleSystem _shuttleSystem = default!;
    [Dependency] private ProtectedGridSystem _protectedGridSystem = default!;
    [Dependency] private KsRaidLayoutSystem _layoutSystem = default!;
    [Dependency] private KsRaidPopulationSystem _populationSystem = default!;
    [Dependency] private KsRaidPowerSystem _powerSystem = default!;
    [Dependency] private KsRaidSecuritySystem _securitySystem = default!;
    [Dependency] private KsRaidHazardSystem _hazardSystem = default!;
    [Dependency] private KsRaidFootprintSystem _footprintSystem = default!;
    [Dependency] private KsRaidGrimeSystem _grimeSystem = default!;
    [Dependency] private KsRaidDoorSystem _doorSystem = default!;
    [Dependency] private KsRaidWallMountSystem _wallMountSystem = default!;
    [Dependency] private KsRaidExitCargoSystem _exitCargoSystem = default!;
    [Dependency] private KsRaidBreachSystem _breachSystem = default!;
    [Dependency] private ISerializationManager _serializationManager = default!;

    // Transient work: the queue that runs the jobs and the jobs in flight.
    private readonly JobQueue _queue = new(JobTime);
    private readonly List<(KsRaidGenerationJob Job, CancellationTokenSource Cancel)> _jobs = new();

    // Completed at the start of the next update, for a job that has done its share of this tick (NextTick).
    private TaskCompletionSource? _nextTick;

    /// <summary>
    ///     How many raid maps are being made right now.
    /// </summary>
    public int RunningJobs => _jobs.Count;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Every job, a cancelled one too, that waits for this tick goes on; then the queue runs them.
        if (_nextTick is { } nextTick)
        {
            _nextTick = null;
            nextTick.SetResult();
        }

        _queue.Process();

        // Reporting a result can start the next generation, so walk a copy.
        foreach (var (job, cancel) in _jobs.ToArray())
        {
            if (job.Status != JobStatus.Finished)
                continue;

            _jobs.Remove((job, cancel));
            cancel.Dispose();

            if (job.Exception != null)
                Log.Warning($"Raid generation for rule {ToPrettyString(job.RuleUid)} failed: {job.Exception.Message}");

            ReportResult(job.RuleUid, job.Exception == null ? job.Result : null);
        }
    }

    /// <summary>
    ///     Tells the rule its map is made, or null when it could not be; a rule gone meanwhile has no use for it.
    /// </summary>
    private void ReportResult(EntityUid ruleUid, EntityUid? mapUid)
    {
        if (!HasComp<KsExtractionRuleComponent>(ruleUid))
        {
            if (mapUid != null)
                QueueDel(mapUid);

            return;
        }

        var finishedEv = new KsRaidGenerationFinishedEvent(mapUid);
        RaiseLocalEvent(ruleUid, ref finishedEv);
    }

    /// <summary>
    ///     Starts making a raid map. The rule is told through <see cref="KsRaidGenerationFinishedEvent"/>.
    /// </summary>
    public void Start(Entity<KsExtractionRuleComponent> rule, ProtoId<KsRaidThemePrototype> theme, int seed, int raidIndex)
    {
        var cancel = new CancellationTokenSource();
        var job = new KsRaidGenerationJob(
            JobTime,
            EntityManager,
            ProtoMan,
            Loc,
            Log,
            _mapSystem,
            _metaDataSystem,
            _atmosphereSystem,
            _dungeonSystem,
            _shuttleSystem,
            _protectedGridSystem,
            _layoutSystem,
            _populationSystem,
            _powerSystem,
            _securitySystem,
            _hazardSystem,
            _breachSystem,
            _footprintSystem,
            _grimeSystem,
            _doorSystem,
            _wallMountSystem,
            _exitCargoSystem,
            NextTick,
            rule.Owner,
            theme,
            requests => GetDungeonConfig(ProtoMan.Index(theme), requests),
            rule.Comp.ExtractionPoint is { } extractionPoint ? (EntProtoId?) extractionPoint : null,
            seed,
            raidIndex,
            cancel.Token);

        _jobs.Add((job, cancel));
        _queue.EnqueueJob(job);
    }

    /// <summary>
    ///     A task that completes at the start of the next update, before the queue runs: a job that waits for it does
    ///         nothing more this tick.
    /// </summary>
    private Task NextTick()
    {
        return (_nextTick ??= new TaskCompletionSource()).Task;
    }

    /// <summary>
    ///     The dungeon config a theme's raids are generated from: its config, or where the theme names presets of its
    ///         own, a copy of the config with those in place of every <see cref="PrefabDunGen"/>'s. Where an attempt asks
    ///         for special rooms, a copy whose every <see cref="PrefabDunGen"/> is asked for them. The prototype itself
    ///         is never changed.
    /// </summary>
    public DungeonConfig GetDungeonConfig(KsRaidThemePrototype theme, List<KsSpecialRoomRequest>? specialRooms = null)
    {
        DungeonConfig config = ProtoMan.Index(theme.Dungeon);
        var hasSpecialRooms = specialRooms is { Count: > 0 };
        if (theme.Presets == null && !hasSpecialRooms)
            return config;

        var copy = _serializationManager.CreateCopy(config, notNullableOverride: true);
        foreach (var layer in copy.Layers)
        {
            if (layer is not PrefabDunGen prefab)
                continue;

            if (theme.Presets != null)
                prefab.Presets = new List<ProtoId<DungeonPresetPrototype>>(theme.Presets);

            if (hasSpecialRooms)
                prefab.KsSpecialRooms = new List<KsSpecialRoomRequest>(specialRooms!);
        }

        return copy;
    }

    /// <summary>
    ///     Stops the rule's running job, if any, and deletes a map it had already finished but not handed over. A job
    ///         stopped while its dungeon is still being generated deletes its own map once that is done.
    /// </summary>
    public void Cancel(EntityUid ruleUid)
    {
        foreach (var (job, cancel) in _jobs.ToArray())
        {
            if (job.RuleUid != ruleUid)
                continue;

            _jobs.Remove((job, cancel));
            cancel.Cancel();

            if (job.Status == JobStatus.Finished && job.Result is { } finishedMapUid)
                QueueDel(finishedMapUid);

            cancel.Dispose();
        }
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        foreach (var (job, cancel) in _jobs)
        {
            cancel.Cancel();
            cancel.Dispose();
        }

        _jobs.Clear();
    }
}
