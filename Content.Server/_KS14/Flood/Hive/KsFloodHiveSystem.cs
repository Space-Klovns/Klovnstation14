using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Forms;
using Content.Server.Station.Systems;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Owns the hive entity: how far the infestation has come, and how many more autonomous forms it may field.
/// </summary>
public sealed partial class KsFloodHiveSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private StationSystem _stationSystem = default!;

    private static readonly EntProtoId<KsFloodHiveComponent> HivePrototype = "KsFloodHive";
    public static readonly TimeSpan CensusInterval = TimeSpan.FromSeconds(1);

    private TimeSpan _nextCensus;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextCensus)
            return;

        _nextCensus = _gameTiming.CurTime + CensusInterval;
        TakeCensus();
    }

    /// <summary>
    /// The hive's data, for reading. Until the hive entity exists nothing has happened to it, so the prototype's
    /// starting values answer instead: writing to those changes the prototype for every later round.
    /// </summary>
    public KsFloodHiveComponent GetState()
        => TryGetHive(out var hive) ? hive.Comp : HivePrototype.Get(ProtoMan, Factory);

    /// <summary>
    /// The hive entity, spawned if there is none yet. Only for writing: reads go through <see cref="GetState"/>.
    /// </summary>
    public Entity<KsFloodHiveComponent> EnsureHive()
    {
        if (TryGetHive(out var hive))
            return hive;

        var hiveUid = Spawn(HivePrototype, MapCoordinates.Nullspace);
        return (hiveUid, Comp<KsFloodHiveComponent>(hiveUid));
    }

    /// <summary>
    /// Records that a player joined the Flood.
    /// </summary>
    public void StartOutbreak()
        => EnsureHive().Comp.OutbreakStarted = true;

    /// <summary>
    /// Records one converted host, and counts the hive again in case that reaches a new stage.
    /// </summary>
    public void AddInfectedHost()
    {
        EnsureHive().Comp.InfectedHosts++;
        RequestCensus();
    }

    /// <summary>
    /// Replaces the overseer's directive, and starts the cooldown on the next change.
    /// </summary>
    public void SetDirective(string directive)
    {
        var hive = EnsureHive();
        hive.Comp.Directive = directive;
        hive.Comp.NextDirective = _gameTiming.CurTime + hive.Comp.DirectiveCooldown;
        RequestCensus();
    }

    /// <summary>
    /// Starts the hive's recovery from losing its overseer, or starts it over.
    /// </summary>
    public Entity<KsFloodHiveComponent> StartRecovery()
    {
        var hive = EnsureHive();
        hive.Comp.RecoverAt = _gameTiming.CurTime + hive.Comp.RecoveryTime;
        return hive;
    }

    /// <summary>
    /// Counts the hive on the next tick rather than at the end of the interval.
    /// </summary>
    public void RequestCensus()
        => _nextCensus = TimeSpan.Zero;

    /// <summary>
    /// The infestation stage that an amount of carpet and converted hosts amounts to, 0 being none.
    /// </summary>
    public int GetStage(int carpet, int infectedHosts)
    {
        var stages = GetState().Stages;
        for (var i = stages.Count; i > 0; i--)
        {
            var stage = stages[i - 1];
            if (carpet >= stage.Carpet || infectedHosts >= stage.InfectedHosts)
                return i;
        }

        return 0;
    }

    /// <summary>
    /// How many times faster than the smallest hive this one converts the station. Follows the carpet that is alive now,
    /// so that burning it away slows the hive down again.
    /// </summary>
    public float GetConversionSpeed()
    {
        var state = GetState();
        var size = Math.Clamp((float)CountCarpet() / Math.Max(1, state.MaxConversionSpeedCarpet), 0f, 1f);
        return MathHelper.Lerp(1f, state.MaxConversionSpeed, size);
    }

    /// <summary>
    /// Whether anything of the Flood is alive, players included.
    /// </summary>
    public bool HasLivingForms()
    {
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!TerminatingOrDeleted(uid) && _formSystem.IsLiving(uid))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether one more autonomous form may live.
    /// </summary>
    /// <param name="infectors">Whether to ask about infectors, or about every other form.</param>
    public bool CanSpawn(bool infectors)
        => GetRemainingCapacity(infectors) > 0;

    /// <summary>
    /// Whether one more autonomous form of this prototype may live.
    /// </summary>
    public bool CanSpawn(EntProtoId prototype)
        => CanSpawn(infectors: IsInfector(prototype));

    /// <summary>
    /// Whether a prototype counts against the infector cap rather than the cap on other forms.
    /// </summary>
    public bool IsInfector(EntProtoId prototype)
    {
        return ProtoMan.Index(prototype).TryGetComponent<KsFloodFormComponent>(out var formComponent, Factory) &&
               formComponent.Form == KsFloodFormKind.Infector;
    }

    /// <summary>
    /// How many more autonomous forms may live.
    /// </summary>
    /// <param name="infectors">Whether to ask about infectors, or about every other form.</param>
    public int GetRemainingCapacity(bool infectors)
    {
        var remaining = GetState().PopulationCap;
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if ((formComponent.Form == KsFloodFormKind.Infector) != infectors || !_formSystem.IsLiving(uid) ||
                !_formSystem.IsAutonomous(uid))
                continue;

            remaining -= _swarmSystem.GetMembers(uid);
            if (remaining <= 0)
                return 0;
        }

        return remaining;
    }

    /// <summary>
    /// Finds existing round state without creating a new hive.
    /// </summary>
    public bool TryGetHive(out Entity<KsFloodHiveComponent> hive)
    {
        var query = EntityQueryEnumerator<KsFloodHiveComponent>();
        while (query.MoveNext(out var uid, out var hiveComponent))
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            hive = (uid, hiveComponent);
            return true;
        }

        hive = default;
        return false;
    }

    private void TakeCensus()
    {
        var (living, units, infectors) = CountForms();
        var stations = new HashSet<EntityUid>();
        var carpet = CountCarpet(stations);
        RaiseStage(carpet);

        var ev = new KsFloodHiveCensusEvent(living, units, infectors, CountGrowths(), carpet, stations);
        RaiseLocalEvent(ref ev);
    }

    private void RaiseStage(int carpet)
    {
        var state = GetState();
        var stage = GetStage(carpet, state.InfectedHosts);
        if (stage > state.Stage)
            EnsureHive().Comp.Stage = stage;
    }

    private (int Living, int Units, int Infectors) CountForms()
    {
        var living = 0;
        var units = 0;
        var infectors = 0;
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if (!_formSystem.IsLiving(uid))
                continue;

            living += _swarmSystem.GetMembers(uid);
            if (!_formSystem.IsAutonomous(uid))
                continue;

            if (formComponent.Form == KsFloodFormKind.Infector)
                infectors += _swarmSystem.GetMembers(uid);
            else
                units += _swarmSystem.GetMembers(uid);
        }

        return (living, units, infectors);
    }

    private int CountCarpet(HashSet<EntityUid>? stations = null)
    {
        var total = 0;
        var query = EntityQueryEnumerator<KsFloodCarpetGridComponent>();
        while (query.MoveNext(out var gridUid, out var carpetGridComponent))
        {
            if (carpetGridComponent.Carpet.Count == 0)
                continue;

            total += carpetGridComponent.Carpet.Count;
            if (stations != null && _stationSystem.GetOwningStation(gridUid) is { } stationUid)
                stations.Add(stationUid);
        }

        return total;
    }

    private int CountGrowths()
    {
        var count = 0;
        var query = EntityQueryEnumerator<KsFloodGrowthComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!EntityManager.IsQueuedForDeletion(uid))
                count++;
        }

        return count;
    }
}
