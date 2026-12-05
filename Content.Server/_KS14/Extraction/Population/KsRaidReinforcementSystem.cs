using System.Numerics;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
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
///         Arrivals stand where no contractor can see them and none is near; they stop before the purge, and with
///         the raid.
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
    [Dependency] private MobStateSystem _mobStateSystem = default!;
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
            if (theme.Zones[group.Zone].Reinforcement is { } reinforcement)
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
            var reinforcement = theme.Zones[group.Zone].Reinforcement!;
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

                if (!TryArrive(raid, (raid.Comp2.GridUid, gridComponent), theme, group, reinforcement))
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
            if (TerminatingOrDeleted(contractorUid)
                || Transform(contractorUid).MapUid != raid.Owner
                || _mobStateSystem.IsDead(contractorUid))
                continue;

            _watchers.Add((contractorUid, Vector2.Transform(_transformSystem.GetWorldPosition(contractorUid), inverseMatrix)));
        }
    }

    /// <summary>
    ///     Brings up to <see cref="KsRaidZoneReinforcement.GroupSize"/> NPCs, never past the group's plan or the
    ///         theme's cap, onto unseen tiles clear of the contractors, round one anchor. False if none was brought.
    /// </summary>
    private bool TryArrive(
        Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidReinforcementGroup group,
        KsRaidZoneReinforcement reinforcement)
    {
        var wanted = Math.Min(Math.Min(group.Target - group.Members.Count, reinforcement.GroupSize), theme.MaxNpcs - CountNpcs(raid));
        if (wanted <= 0)
            return false;

        // Entries a group of arrivals is drawn from: those not limited per raid.
        var entries = new List<KsRaidNpcEntry>();
        var totalWeight = 0f;
        foreach (var entry in theme.Zones[group.Zone].Npcs)
        {
            if (entry.MaxPerRaid == null && entry.Weight > 0f)
            {
                entries.Add(entry);
                totalWeight += entry.Weight;
            }
        }

        if (entries.Count == 0)
            return false;

        // The same tiles the opening population keeps clear.
        var keptClear = _raidPopulationSystem.GetKeptClearTiles((raid.Owner, raid.Comp2));
        var candidates = new List<Vector2i>();
        foreach (var room in group.Rooms)
        {
            foreach (var tile in room.Tiles)
            {
                if (raid.Comp2.Distance.TryGetValue(tile, out var steps)
                    && steps > theme.NpcSafeDistance
                    && !keptClear.Contains(tile))
                    candidates.Add(tile);
            }
        }

        _random.Shuffle(candidates);

        // The anchor: the first candidate that passes; the rest of the group takes the passing tiles nearest it.
        var tried = 0;
        Vector2i? anchorTile = null;
        foreach (var tile in candidates)
        {
            if (tried >= reinforcement.TilesTried)
                break;

            if (IsBlocked(grid, tile))
                continue;

            tried++;
            if (IsAcceptable(grid, tile, reinforcement))
            {
                anchorTile = tile;
                break;
            }
        }

        if (anchorTile is not { } anchor)
            return false;

        candidates.Sort((first, second) => Distance(anchor, first).CompareTo(Distance(anchor, second)));

        var arrived = 0;
        _usedTiles.Clear();
        tried = 0;
        foreach (var tile in candidates)
        {
            if (arrived >= wanted || tried >= reinforcement.TilesTried)
                break;

            if (IsBlocked(grid, tile) || _usedTiles.Contains(tile))
                continue;

            tried++;
            if (!IsAcceptable(grid, tile, reinforcement))
                continue;

            var entry = PickEntry(entries, totalWeight);
            var npcUid = SpawnAtPosition(entry.Entity, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
            _usedTiles.Add(tile);
            _raidPopulationSystem.PrepareNpc(npcUid);

            if (!HasComp<MobStateComponent>(npcUid))
            {
                Log.Warning($"Reinforcement entry {entry.Entity} made {ToPrettyString(npcUid)}, which is not a mob: it is not counted.");
                continue;
            }

            var memberComponent = EnsureComp<KsRaidGroupMemberComponent>(npcUid);
            memberComponent.RaidMapUid = raid.Owner;
            memberComponent.Group = group.Key;
            group.Members.Add(npcUid);
            arrived++;
        }

        return arrived > 0;
    }

    private KsRaidNpcEntry PickEntry(List<KsRaidNpcEntry> entries, float totalWeight)
    {
        var pick = _random.NextFloat() * totalWeight;
        foreach (var entry in entries)
        {
            pick -= entry.Weight;
            if (pick < 0f)
                return entry;
        }

        return entries[^1];
    }

    private bool IsBlocked(Entity<MapGridComponent> grid, Vector2i tile)
    {
        return _turfSystem.IsTileBlocked(grid.Owner, tile, CollisionGroup.MobMask, grid: grid.Comp);
    }

    /// <summary>
    ///     Clear of every contractor and out of their sight. Cached for one pass of arrivals: sight is a ray cast.
    /// </summary>
    private bool IsAcceptable(Entity<MapGridComponent> grid, Vector2i tile, KsRaidZoneReinforcement reinforcement)
    {
        if (!_tileAcceptable.TryGetValue(tile, out var acceptable))
        {
            acceptable = _raidSightSystem.IsClear(grid, tile, _watchers, reinforcement.Clearance)
                         && !_raidSightSystem.IsSeen(grid, tile, _watchers, reinforcement.SightRange);
            _tileAcceptable[tile] = acceptable;
        }

        return acceptable;
    }

    /// <summary>
    ///     The living mobs on the raid map that are not contractors, whoever put them there.
    /// </summary>
    private int CountNpcs(Entity<KsRaidReinforcementStateComponent, KsRaidMapComponent> raid)
    {
        var count = 0;
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var mobStateComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == raid.Owner
                && mobStateComponent.CurrentState != MobState.Dead
                && !raid.Comp1.Contractors.Contains(uid))
                count++;
        }

        return count;
    }

    private static int Distance(Vector2i first, Vector2i second)
    {
        return Math.Abs(first.X - second.X) + Math.Abs(first.Y - second.Y);
    }
}
