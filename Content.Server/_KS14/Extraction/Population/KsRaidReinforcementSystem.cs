using System.Numerics;
using Content.Server._KS14.Extraction.Contractors;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     Keeps a raid's scavengers at a believable number: the opening holds only part of what a zone with
///         <see cref="KsRaidZoneReinforcement"/> planned (<see cref="KsRaidPopulationSystem"/>), and each sector gets a
///         small group of arrivals every <see cref="KsRaidZoneReinforcement.Interval"/> while it is below that plan.
///         A zone's <see cref="KsRaidZone.Strays"/> are a group of their own per sector. Arrivals stand where no
///         contractor can see them and none is near, away from the group's living members; they stop before the
///         purge, and with the raid.
/// </summary>
/// <remarks>
///     Nothing is scanned between arrivals: <see cref="Update"/> compares one time per raid map. The count is held
///         as each group's set of live members, kept by deaths and deletions, never recounted from the map. The raid's
///         <see cref="KsRaidThemePrototype.MaxNpcs"/> is only looked at when a group arrives.
/// </remarks>
public sealed partial class KsRaidReinforcementSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private KsRaidContractorSystem _contractorSystem = default!;
    [Dependency] private KsRaidSightSystem _raidSightSystem = default!;
    [Dependency] private KsRaidPopulationSystem _raidPopulationSystem = default!;
    [Dependency] private KsExtractionRuleSystem _extractionRuleSystem = default!;
    [Dependency] private EntityQuery<KsRaidReinforcementStateComponent> _stateQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private readonly List<int> _dueGroups = new();
    private readonly List<(EntityUid Uid, Vector2 Position)> _watchers = new();
    private readonly Dictionary<Vector2i, bool> _tileAcceptable = new();
    private readonly HashSet<Vector2i> _usedTiles = new();

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent)
            || !TryComp(args.RaidMapUid, out KsRaidMapComponent? raidMapComponent))
            return;

        var theme = ProtoMan.Index(raidMapComponent.Theme);
        var now = _gameTiming.CurTime;
        stateComponent.GroupNextArrival.Clear();
        foreach (var (key, group) in stateComponent.Groups)
        {
            if (KsRaidNpcSource.Of(theme, group).Reinforcement is { } reinforcement)
                stateComponent.GroupNextArrival[key] = now + reinforcement.Interval;
        }

        UpdateNextArrival(stateComponent);
    }

    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        RemComp<KsRaidReinforcementStateComponent>(args.RaidMapUid);
    }

    [SubscribeLocalEvent]
    private void OnDeployed(ref KsRaidDeployedEvent args)
    {
        if (_stateQuery.TryComp(args.RaidMapUid, out var stateComponent))
            stateComponent.Contractors.Add(args.MobUid);
    }

    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidReinforcementStateComponent>();
        while (query.MoveNext(out var stateComponent))
        {
            if (stateComponent.RuleUid == args.RuleUid)
                stateComponent.Contractors.Remove(args.MobUid);
        }
    }

    // MobStateChangedEvent is a by-value class event, which the engine's Entity<T> handlers do not take (RA0054).
    [SubscribeLocalEvent]
    private void OnMobStateChanged(EntityUid uid, KsRaidGroupMemberComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            RemoveMember((uid, component));
    }

    [SubscribeLocalEvent]
    private void OnMemberShutdown(Entity<KsRaidGroupMemberComponent> entity, ref ComponentShutdown args)
    {
        RemoveMember(entity);
    }

    private void RemoveMember(Entity<KsRaidGroupMemberComponent> entity)
    {
        if (_stateQuery.TryComp(entity.Comp.RaidMapUid, out var stateComponent)
            && stateComponent.Groups.TryGetValue(entity.Comp.Group, out var group))
        {
            group.Members.Remove(entity.Owner);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsRaidReinforcementStateComponent, KsRaidMapComponent>();
        while (query.MoveNext(out var mapUid, out var stateComponent, out var raidMapComponent))
        {
            if (stateComponent.GroupNextArrival.Count == 0 || now < stateComponent.NextArrival)
                continue;

            ArriveDue((mapUid, stateComponent, raidMapComponent), now);
        }
    }

    /// <summary>
    ///     Every group that is due: stopped if the raid is near its end, else topped up if below its plan, and
    ///         scheduled again.
    /// </summary>
    private void ArriveDue(Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid, TimeSpan now)
    {
        var stateComponent = raid.Comp1;
        var theme = ProtoMan.Index(raid.Comp2.Theme);
        var remaining = _extractionRuleSystem.GetTimeRemaining(stateComponent.RuleUid);

        _dueGroups.Clear();
        foreach (var (key, nextArrival) in stateComponent.GroupNextArrival)
        {
            if (now >= nextArrival)
                _dueGroups.Add(key);
        }

        var watchersBuilt = false;
        foreach (var key in _dueGroups)
        {
            var group = stateComponent.Groups[key];
            var source = KsRaidNpcSource.Of(theme, group);
            var reinforcement = source.Reinforcement!;
            if (remaining is not { } timeLeft || timeLeft < reinforcement.StopBeforeEnd)
            {
                stateComponent.GroupNextArrival.Remove(key);
                continue;
            }

            var next = reinforcement.Interval;
            if (group.Members.Count < group.Target
                && _gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent))
            {
                if (!watchersBuilt)
                {
                    BuildWatchers(raid, gridComponent);
                    watchersBuilt = true;
                }

                if (!TryArrive(raid, (raid.Comp2.GridUid, gridComponent), theme, group, source))
                    next = reinforcement.RetryDelay;
            }

            stateComponent.GroupNextArrival[key] = now + next;
        }

        UpdateNextArrival(stateComponent);
        _tileAcceptable.Clear();
    }

    private void UpdateNextArrival(KsRaidReinforcementStateComponent stateComponent)
    {
        var earliest = TimeSpan.MaxValue;
        foreach (var nextArrival in stateComponent.GroupNextArrival.Values)
        {
            if (nextArrival < earliest)
                earliest = nextArrival;
        }

        stateComponent.NextArrival = stateComponent.GroupNextArrival.Count == 0 ? TimeSpan.Zero : earliest;
    }

    private void BuildWatchers(Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid, MapGridComponent gridComponent)
    {
        _watchers.Clear();
        var inverseMatrix = _transformSystem.GetInvWorldMatrix(raid.Comp2.GridUid);
        foreach (var contractorUid in raid.Comp1.Contractors)
        {
            if (!_contractorSystem.IsPresent(contractorUid, raid.Owner))
                continue;

            _watchers.Add((contractorUid, Vector2.Transform(_transformSystem.GetWorldPosition(contractorUid), inverseMatrix)));
        }
    }
}
