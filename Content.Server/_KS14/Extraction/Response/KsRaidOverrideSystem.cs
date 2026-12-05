using System.Numerics;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Home;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     The Redacted's early purge. At a raid's start a console is put in the core (<see cref="KsRaidResonatorControlComponent"/>).
///         The squads that reach the core (<see cref="KsRaidResponseArrivedEvent"/>) are its crew: each one's post becomes the tile
///         in front of it, so the squad's own walk-home brings it back to work there. Once the plant has power the crew wind
///         the override up for <see cref="KsRaidOverrideComponent.WindUp"/>, and if one of them is at the console when it
///         completes, the rule's end is cut to <see cref="KsRaidOverrideComponent.Countdown"/>
///         (<see cref="KsExtractionRuleSystem.TrySetTimeRemaining"/>: the purge clock, the lead-up and the watches follow the end
///         time by themselves).
/// </summary>
/// <remarks>
///     Everything that stops it is an event: the crew's deaths and removal, the plant's power going down
///         (<see cref="KsRaidPowerChangedEvent"/>), a contractor working the console, an admin. Stopping puts the end time back
///         as it was. The only thing on a clock is the wind-up's end, one comparison a tick on the raid map's state.
/// </remarks>
public sealed partial class KsRaidOverrideSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidPowerSystem _raidPowerSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private KsRaidAnnouncementSystem _raidAnnouncementSystem = default!;
    [Dependency] private NpcHomeSystem _npcHomeSystem = default!;
    [Dependency] private SharedKsRaidResonatorControlSystem _consoleSystem = default!;
    [Dependency] private EntityQuery<KsRaidOverrideComponent> _overrideQuery = default!;
    [Dependency] private EntityQuery<KsRaidOverrideStateComponent> _stateQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsExtractionRuleComponent> _ruleQuery = default!;
    [Dependency] private EntityQuery<KsRaidResponseStateComponent> _responseStateQuery = default!;
    [Dependency] private EntityQuery<KsRaidResonatorControlComponent> _consoleQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly LocId RequestMessage = "ks-extraction-announce-override-request";
    private static readonly LocId RunningMessage = "ks-extraction-announce-override-running";
    private static readonly LocId LiftedMessage = "ks-extraction-announce-override-lifted";
    private static readonly LocId PowerRestoredMessage = "ks-extraction-announce-power-restored-remote";

    /// <summary>
    ///     What stopped the override: it decides what the console is left as and whether the crew can start again.
    /// </summary>
    private enum AbortReason : byte
    {
        /// <summary>
        ///     A contractor at the console, an admin, or the plant's power.
        /// </summary>
        Stopped,

        /// <summary>
        ///     The crew are dead; a squad that arrives later can start it again.
        /// </summary>
        CrewLost,
    }

    #region Placing the console

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        if (!_overrideQuery.TryComp(args.RuleUid, out var overrideComponent)
            || !_raidMapQuery.TryComp(args.RaidMapUid, out var raidMapComponent)
            || !_gridQuery.TryComp(raidMapComponent.GridUid, out var gridComponent))
            return;

        var stateComponent = EnsureComp<KsRaidOverrideStateComponent>(args.RaidMapUid);
        stateComponent.RuleUid = args.RuleUid;

        if (TryPlaceConsole((raidMapComponent.GridUid, gridComponent), raidMapComponent, overrideComponent, out var consoleUid, out var front))
        {
            stateComponent.ConsoleUid = consoleUid;
            stateComponent.ConsoleFront = front;
            return;
        }

        Log.Warning($"Raid override on {ToPrettyString(args.RaidMapUid)} found no place for its console; no override this raid.");
        stateComponent.Stage = KsRaidOverrideStage.Done;
    }

    /// <summary>
    ///     The reachable free tile nearest the centre with a wall behind it and open floor in front, away from doors and from
    ///         the places people come in and go out by; failing that, the nearest free one with any open floor beside it.
    ///         The same raid gives the same place.
    /// </summary>
    private bool TryPlaceConsole(
        Entity<MapGridComponent> grid,
        KsRaidMapComponent raidMapComponent,
        KsRaidOverrideComponent overrideComponent,
        out EntityUid consoleUid,
        out EntityCoordinates front)
    {
        consoleUid = default;
        front = default;

        var centre = KsRaidTileSystem.FindCentre(raidMapComponent);
        var tiles = _raidTileSystem.ClassifyTiles(grid);
        Vector2i? bestTile = null;
        var bestFront = Vector2i.Zero;
        var bestWalled = false;
        var bestDistance = int.MaxValue;

        foreach (var tile in raidMapComponent.Distance.Keys)
        {
            var offset = tile - centre;
            if (tile == centre
                || Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) > overrideComponent.ConsoleSearchRadius
                || KsRaidTileSystem.GetFlags(tiles, tile) != KsRaidTileFlags.Free
                || raidMapComponent.InsertionTiles.Contains(tile)
                || raidMapComponent.ExtractionTiles.Contains(tile))
                continue;

            var nextToDoor = false;
            foreach (var neighbour in KsRaidTileSystem.Neighbours)
            {
                if ((KsRaidTileSystem.GetFlags(tiles, tile + neighbour) & KsRaidTileFlags.Door) != 0)
                    nextToDoor = true;
            }

            if (nextToDoor)
                continue;

            var distance = offset.X * offset.X + offset.Y * offset.Y;
            foreach (var direction in KsRaidTileSystem.Neighbours)
            {
                var frontTile = tile + direction;
                if (KsRaidTileSystem.GetFlags(tiles, frontTile) != KsRaidTileFlags.Free || !raidMapComponent.Distance.ContainsKey(frontTile))
                    continue;

                var walled = (KsRaidTileSystem.GetFlags(tiles, tile - direction) & KsRaidTileFlags.Blocked) != 0;
                var better = bestTile == null
                    || walled && !bestWalled
                    || walled == bestWalled && (distance < bestDistance
                        || distance == bestDistance && Content.Shared._KS14.Procedural.KsTileOrder.Compare(tile, bestTile.Value) < 0);

                if (!better)
                    continue;

                bestTile = tile;
                bestFront = frontTile;
                bestWalled = walled;
                bestDistance = distance;
            }
        }

        if (bestTile is not { } consoleTile)
            return false;

        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, consoleTile);
        consoleUid = SpawnAtPosition(overrideComponent.Console, coordinates);

        // Its front is south; turned so the open floor is in front of it.
        var facing = bestFront - consoleTile;
        _transformSystem.SetLocalRotation(consoleUid, new Vector2(facing.X, facing.Y).GetDir().ToAngle());

        front = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, bestFront);
        return true;
    }

    #endregion

    #region Starting

    /// <summary>
    ///     A squad has reached the core: its members become the crew, working from the console.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnArrived(ref KsRaidResponseArrivedEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent)
            || !_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || stateComponent.Stage == KsRaidOverrideStage.Done)
            return;

        foreach (var memberUid in args.Members)
        {
            if (TerminatingOrDeleted(memberUid) || _mobStateSystem.IsDead(memberUid))
                continue;

            EnsureComp<KsRaidOverrideCrewComponent>(memberUid).RaidMapUid = args.RaidMapUid;
            stateComponent.Crew.Add(memberUid);

            if (overrideComponent.HomeOnConsole && stateComponent.ConsoleUid != null)
                _npcHomeSystem.SetHome(memberUid, stateComponent.ConsoleFront);
        }

        // Their own cut, put right from the core, so the console has power to work with. Anyone else's stays as it is.
        if (overrideComponent.RestorePower
            && !stateComponent.PowerRestored
            && _responseStateQuery.TryComp(args.RaidMapUid, out var responseStateComponent)
            && responseStateComponent.PowerCut == KsRaidResponsePowerCut.Cut
            && !_raidPowerSystem.IsPowered(args.RaidMapUid)
            && _raidPowerSystem.TrySwitchPower(args.RaidMapUid, on: true))
        {
            stateComponent.PowerRestored = true;
            _raidAnnouncementSystem.Announce(args.RaidMapUid, KsPopupMessage.Create(PowerRestoredMessage));
        }

        TryBeginWindUp((args.RaidMapUid, stateComponent), overrideComponent);
    }

    /// <summary>
    ///     The crew start winding the override up, if there are crew, the plant has power, and the raid has time enough for
    ///         the override to be worth it. With too little time it is given up for good.
    /// </summary>
    private void TryBeginWindUp(Entity<KsRaidOverrideStateComponent> map, KsRaidOverrideComponent overrideComponent)
    {
        var stateComponent = map.Comp;
        if (stateComponent.Stage is not (KsRaidOverrideStage.Idle or KsRaidOverrideStage.Aborted)
            || stateComponent.Crew.Count == 0
            || stateComponent.ConsoleUid is not { } consoleUid
            || !_consoleQuery.TryComp(consoleUid, out var consoleComponent)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent))
            return;

        if (!HasTimeToGain(ruleComponent, overrideComponent, overrideComponent.WindUp))
        {
            stateComponent.Stage = KsRaidOverrideStage.Done;
            return;
        }

        if (!_raidPowerSystem.IsPowered(map.Owner))
            return;

        stateComponent.Stage = KsRaidOverrideStage.WindingUp;
        stateComponent.WindUpEnd = _gameTiming.CurTime + overrideComponent.WindUp;
        _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.WindingUp, stateComponent.WindUpEnd);
        _raidAnnouncementSystem.Announce(map.Owner, KsPopupMessage.Create(RequestMessage));
        RaiseChanged(map, ruleComponent);
    }

    private bool HasTimeToGain(KsExtractionRuleComponent ruleComponent, KsRaidOverrideComponent overrideComponent, TimeSpan spent)
    {
        return ruleComponent.Phase == KsRaidPhase.Active
            && ruleComponent.PhaseEnd - _gameTiming.CurTime - spent >= overrideComponent.Countdown + overrideComponent.MinGain;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsRaidOverrideStateComponent>();
        while (query.MoveNext(out var mapUid, out var stateComponent))
        {
            if (stateComponent.Stage == KsRaidOverrideStage.WindingUp && now >= stateComponent.WindUpEnd)
                CompleteWindUp((mapUid, stateComponent));
        }
    }

    /// <summary>
    ///     The wind-up is up: it runs if one of the crew is at the console and the raid still has the time. If none is, they
    ///         were drawn off, and it starts over.
    /// </summary>
    private void CompleteWindUp(Entity<KsRaidOverrideStateComponent> map)
    {
        var stateComponent = map.Comp;
        if (!_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent)
            || stateComponent.ConsoleUid is not { } consoleUid
            || !_consoleQuery.TryComp(consoleUid, out var consoleComponent))
        {
            stateComponent.Stage = KsRaidOverrideStage.Done;
            return;
        }

        if (!HasTimeToGain(ruleComponent, overrideComponent, TimeSpan.Zero))
        {
            stateComponent.Stage = KsRaidOverrideStage.Done;
            _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.Idle);
            RaiseChanged(map, ruleComponent);
            return;
        }

        if (!HasCrewWithin(stateComponent, consoleUid, overrideComponent.WorkRange))
        {
            stateComponent.WindUpEnd = _gameTiming.CurTime + overrideComponent.WindUp;
            _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.WindingUp, stateComponent.WindUpEnd);
            return;
        }

        Run(map, (stateComponent.RuleUid, ruleComponent), overrideComponent, (consoleUid, consoleComponent));
    }

    /// <summary>
    ///     Cuts the raid's end to the countdown, keeping the end it had.
    /// </summary>
    private void Run(
        Entity<KsRaidOverrideStateComponent> map,
        Entity<KsExtractionRuleComponent> rule,
        KsRaidOverrideComponent overrideComponent,
        Entity<KsRaidResonatorControlComponent> console)
    {
        var stateComponent = map.Comp;
        stateComponent.OriginalEnd = rule.Comp.PhaseEnd;
        if (!_ruleSystem.TrySetTimeRemaining(rule, overrideComponent.Countdown))
        {
            stateComponent.OriginalEnd = null;
            stateComponent.Stage = KsRaidOverrideStage.Done;
            return;
        }

        stateComponent.Stage = KsRaidOverrideStage.Running;
        _consoleSystem.SetStage(console, KsRaidResonatorControlStage.Running, rule.Comp.PhaseEnd);
        _raidAnnouncementSystem.Announce(map.Owner, MinutesAndSeconds(RunningMessage, overrideComponent.Countdown));
        RaiseChanged(map, rule.Comp);
    }

    #endregion

    #region Stopping

    /// <summary>
    ///     Stops the winding up or the running override and puts the end time back as it was, unless it has gone past
    ///         meanwhile or someone moved it later. The console goes quiet, and the raid says so.
    /// </summary>
    private bool Abort(Entity<KsRaidOverrideStateComponent> map, AbortReason reason)
    {
        var stateComponent = map.Comp;
        if (stateComponent.Stage is not (KsRaidOverrideStage.WindingUp or KsRaidOverrideStage.Running)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent))
            return false;

        var now = _gameTiming.CurTime;
        if (stateComponent.OriginalEnd is { } originalEnd && originalEnd > now && originalEnd > ruleComponent.PhaseEnd)
            _ruleSystem.TrySetTimeRemaining((stateComponent.RuleUid, ruleComponent), originalEnd - now);

        stateComponent.OriginalEnd = null;
        stateComponent.Forced = false;
        stateComponent.Stage = reason == AbortReason.CrewLost ? KsRaidOverrideStage.Idle : KsRaidOverrideStage.Aborted;

        if (stateComponent.ConsoleUid is { } consoleUid && _consoleQuery.TryComp(consoleUid, out var consoleComponent))
            _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.Idle);

        var remaining = ruleComponent.Phase == KsRaidPhase.Active ? ruleComponent.PhaseEnd - now : TimeSpan.Zero;
        _raidAnnouncementSystem.Announce(map.Owner, MinutesAndSeconds(LiftedMessage, remaining));
        RaiseChanged(map, ruleComponent);
        return true;
    }

    /// <summary>
    ///     The plant going down stops it; coming back up starts the crew from the beginning.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidPowerChanged(ref KsRaidPowerChangedEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent))
            return;

        if (!args.Powered)
        {
            Abort((args.RaidMapUid, stateComponent), AbortReason.Stopped);
            return;
        }

        if (_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent))
            TryBeginWindUp((args.RaidMapUid, stateComponent), overrideComponent);
    }

    /// <summary>
    ///     A member of the crew died. A class event, so the handler keeps its (uid, component, args) shape.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCrewMobStateChanged(EntityUid uid, KsRaidOverrideCrewComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            RemoveCrew((uid, component));
    }

    /// <summary>
    ///     A member of the crew was deleted, or gibbed.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCrewShutdown(Entity<KsRaidOverrideCrewComponent> entity, ref ComponentShutdown args)
    {
        RemoveCrew(entity);
    }

    private void RemoveCrew(Entity<KsRaidOverrideCrewComponent> crew)
    {
        if (!_stateQuery.TryComp(crew.Comp.RaidMapUid, out var stateComponent)
            || !stateComponent.Crew.Remove(crew.Owner)
            || stateComponent.Crew.Count != 0
            || stateComponent.Forced
            || TerminatingOrDeleted(crew.Comp.RaidMapUid))
            return;

        Abort((crew.Comp.RaidMapUid, stateComponent), AbortReason.CrewLost);
    }

    /// <summary>
    ///     The purge is here: nothing left to stop.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent))
            return;

        stateComponent.Stage = KsRaidOverrideStage.Done;
        stateComponent.OriginalEnd = null;
    }

    /// <summary>
    ///     A contractor at the console, none of the crew near it, stops the override.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAbortRequested(Entity<KsRaidResonatorControlComponent> entity, ref KsRaidResonatorAbortRequestedEvent args)
    {
        if (TryGetMap(entity.Owner, out var map))
            Abort(map, AbortReason.Stopped);
    }

    /// <summary>
    ///     The console is defended while any of the crew stands within <see cref="KsRaidOverrideComponent.DefenseRange"/> of it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCanAbort(Entity<KsRaidResonatorControlComponent> entity, ref KsRaidResonatorCanAbortEvent args)
    {
        if (!TryGetMap(entity.Owner, out var map)
            || !_overrideQuery.TryComp(map.Comp.RuleUid, out var overrideComponent))
            return;

        if (HasCrewWithin(map.Comp, entity.Owner, overrideComponent.DefenseRange))
            args.Cancelled = true;
    }

    #endregion

    #region Admin

    /// <summary>
    ///     Runs the override now, as an admin: no wind-up, and the crew's death does not stop it. False without a console, with
    ///         one already running, or with too little time left.
    /// </summary>
    public bool TryForceRun(EntityUid raidMapUid)
    {
        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent)
            || stateComponent.Stage == KsRaidOverrideStage.Running
            || stateComponent.ConsoleUid is not { } consoleUid
            || !_consoleQuery.TryComp(consoleUid, out var consoleComponent)
            || !_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent)
            || !HasTimeToGain(ruleComponent, overrideComponent, TimeSpan.Zero))
            return false;

        stateComponent.Forced = true;
        Run((raidMapUid, stateComponent), (stateComponent.RuleUid, ruleComponent), overrideComponent, (consoleUid, consoleComponent));
        return stateComponent.Stage == KsRaidOverrideStage.Running;
    }

    /// <summary>
    ///     Stops the winding up or running override, as an admin. False if there is none.
    /// </summary>
    public bool TryAbort(EntityUid raidMapUid)
    {
        return _stateQuery.TryComp(raidMapUid, out var stateComponent) && Abort((raidMapUid, stateComponent), AbortReason.Stopped);
    }

    public KsRaidOverrideStage GetStage(EntityUid raidMapUid)
    {
        return _stateQuery.TryComp(raidMapUid, out var stateComponent) ? stateComponent.Stage : KsRaidOverrideStage.Done;
    }

    /// <summary>
    ///     What the override is doing, for the admin command. Null if the raid map has none.
    /// </summary>
    public KsRaidOverrideStatus? GetStatus(EntityUid raidMapUid)
    {
        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent))
            return null;

        var now = _gameTiming.CurTime;
        TimeSpan? remaining = null;
        if (_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent) && ruleComponent.Phase == KsRaidPhase.Active)
            remaining = ruleComponent.PhaseEnd - now;

        return new KsRaidOverrideStatus(
            stateComponent.Stage,
            stateComponent.Stage == KsRaidOverrideStage.WindingUp ? stateComponent.WindUpEnd - now : null,
            stateComponent.Crew.Count,
            stateComponent.OriginalEnd is { } original ? original - now : null,
            remaining,
            stateComponent.ConsoleUid != null);
    }

    #endregion

    private bool TryGetMap(EntityUid consoleUid, out Entity<KsRaidOverrideStateComponent> map)
    {
        map = default;
        if (Transform(consoleUid).MapUid is not { } mapUid || !_stateQuery.TryComp(mapUid, out var stateComponent))
            return false;

        map = (mapUid, stateComponent);
        return true;
    }

    private bool HasCrewWithin(KsRaidOverrideStateComponent stateComponent, EntityUid consoleUid, float range)
    {
        var consolePosition = _transformSystem.GetWorldPosition(consoleUid);
        var rangeSquared = range * range;
        foreach (var crewUid in stateComponent.Crew)
        {
            if (TerminatingOrDeleted(crewUid) || _mobStateSystem.IsDead(crewUid))
                continue;

            if ((_transformSystem.GetWorldPosition(crewUid) - consolePosition).LengthSquared() <= rangeSquared)
                return true;
        }

        return false;
    }

    private void RaiseChanged(Entity<KsRaidOverrideStateComponent> map, KsExtractionRuleComponent ruleComponent)
    {
        var ev = new KsRaidOverrideChangedEvent(map.Comp.RuleUid, map.Owner, map.Comp.Stage, ruleComponent.PhaseEnd);
        RaiseLocalEvent(ref ev);
    }

    private static KsPopupMessage MinutesAndSeconds(LocId id, TimeSpan time)
    {
        var totalSeconds = Math.Max((int) Math.Ceiling(time.TotalSeconds), 0);
        return KsPopupMessage.Create(id, ("minutes", totalSeconds / 60), ("seconds", totalSeconds % 60));
    }
}

/// <summary>
///     What the override is doing now (<see cref="KsRaidOverrideSystem.GetStatus"/>). Times are from now.
/// </summary>
public readonly record struct KsRaidOverrideStatus(
    KsRaidOverrideStage Stage,
    TimeSpan? WindUpLeft,
    int Crew,
    TimeSpan? OriginalRemaining,
    TimeSpan? Remaining,
    bool HasConsole);
