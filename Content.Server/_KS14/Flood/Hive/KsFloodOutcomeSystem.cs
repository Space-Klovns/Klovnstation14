using Content.Server._KS14.Flood.Forms;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.RoundEnd;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Decides how an outbreak ends. The shuttle comes once the Flood outnumbers the crew aboard, the round ends once no
/// crew is left alive, and the stations are told once nothing is left of the Flood, after which the round goes on.
/// </summary>
public sealed partial class KsFloodOutcomeSystem : EntitySystem
{
    [Dependency] private ChatSystem _chatSystem = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private MindSystem _mindSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private RoundEndSystem _roundEndSystem = default!;
    [Dependency] private StationSystem _stationSystem = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;
    [Dependency] private EntityQuery<KsFloodOutcomeComponent> _outcomeQuery = default!;

    // While there is no hive yet, a form that no player ever controlled may be about.
    private static readonly TimeSpan SearchInterval = TimeSpan.FromSeconds(5);

    private TimeSpan _nextSearch;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTicker.RunLevel != GameRunLevel.InRound)
            return;

        if (!_hiveSystem.TryGetHive(out var hive))
        {
            if (_gameTiming.CurTime < _nextSearch)
                return;

            _nextSearch = _gameTiming.CurTime + SearchInterval;
            if (!_hiveSystem.HasLivingForms())
                return;

            hive = _hiveSystem.EnsureHive();
        }

        if (!_outcomeQuery.TryComp(hive, out var outcomeComponent) || _gameTiming.CurTime < outcomeComponent.NextCheck)
            return;

        outcomeComponent.NextCheck = _gameTiming.CurTime + outcomeComponent.CheckInterval;
        CheckOutcome((hive.Owner, outcomeComponent));
    }

    [SubscribeLocalEvent]
    private void OnRoundEndTextAppend(RoundEndTextAppendEvent args)
    {
        var state = _hiveSystem.GetState();
        if (!state.OutbreakStarted && state.InfectedHosts == 0)
            return;

        var tookOver = _hiveSystem.TryGetHive(out var hive) && _outcomeQuery.CompOrNull(hive)?.TookOver == true;
        args.AddLine(Loc.GetString(tookOver ? "ks-flood-round-end-victory"
            : IsFloodLeft() ? "ks-flood-round-end-spreading"
            : "ks-flood-round-end-contained"));
        args.AddLine(Loc.GetString("ks-flood-round-end", ("count", state.InfectedHosts)));
    }

    private void CheckOutcome(Entity<KsFloodOutcomeComponent> entity)
    {
        if (!IsFloodLeft())
        {
            entity.Comp.CrewGoneSince = null;
            CheckAllClear(entity);
            return;
        }

        entity.Comp.GoneSince = null;
        entity.Comp.AllClearGiven = false;

        var (crew, crewAboard) = CountCrew();
        entity.Comp.PeakCrew = Math.Max(entity.Comp.PeakCrew, crew);

        // Where there never was any crew, nothing was taken over. Nor has a scout or a growth alone taken anything over.
        if (crew == 0 && entity.Comp.PeakCrew > 0 &&
            (entity.Comp.FromRule || !entity.Comp.TakeoverNeedsRule) && _hiveSystem.HasLivingForms())
        {
            entity.Comp.CrewGoneSince ??= _gameTiming.CurTime;
            if (_gameTiming.CurTime < entity.Comp.CrewGoneSince + entity.Comp.TakeoverDelay)
                return;

            entity.Comp.TookOver = true;
            _roundEndSystem.EndRound();
            return;
        }

        entity.Comp.CrewGoneSince = null;

        if (entity.Comp.PeakCrew < entity.Comp.MinimumCrew || entity.Comp.EvacuationCalled || _roundEndSystem.IsRoundEndRequested() || CountFightersAboard() <= crewAboard)
            return;

        entity.Comp.EvacuationCalled = true;
        _roundEndSystem.RequestRoundEnd(checkCooldown: false, callReason: Loc.GetString(entity.Comp.EvacuationReason));
    }

    private void CheckAllClear(Entity<KsFloodOutcomeComponent> entity)
    {
        entity.Comp.GoneSince ??= _gameTiming.CurTime;
        if (entity.Comp.AllClearGiven || _gameTiming.CurTime < entity.Comp.GoneSince + entity.Comp.AllClearDelay)
            return;

        entity.Comp.AllClearGiven = true;
        // Whatever comes after this is another outbreak.
        entity.Comp.FromRule = false;
        var sender = Loc.GetString(_hiveSystem.GetState().AlertSender);

        // Those that were never warned have nothing to be relieved of.
        var query = EntityQueryEnumerator<KsFloodStationAlertComponent>();
        while (query.MoveNext(out var stationUid, out _))
        {
            _chatSystem.DispatchStationAnnouncement(
                stationUid,
                Loc.GetString(entity.Comp.AllClearAnnouncement),
                sender,
                colorOverride: entity.Comp.AllClearColor);
        }
    }

    /// <summary>
    /// Records that a game rule started this outbreak, rather than an admin or a stray spawn.
    /// </summary>
    public void MarkFromRule()
    {
        if (_outcomeQuery.TryComp(_hiveSystem.EnsureHive(), out var outcomeComponent))
            outcomeComponent.FromRule = true;
    }

    /// <summary>
    /// Whether there is anything the Flood could still grow back from. Carpet alone makes no forms.
    /// </summary>
    public bool IsFloodLeft()
    {
        // Bodies waiting for a ghost are living forms too.
        if (_hiveSystem.HasLivingForms() ||
            HasAny<KsFloodScoutComponent>() || HasAny<KsFloodScoutRoleComponent>() ||
            HasAny<KsFloodGrowthComponent>() || HasAny<KsFloodSporeTrapComponent>())
            return true;

        var query = EntityQueryEnumerator<KsFloodOutbreakRuleComponent, ActiveGameRuleComponent>();
        while (query.MoveNext(out _, out var ruleComponent, out _))
        {
            if (ruleComponent.PendingGrid != null)
                return true;
        }

        return false;
    }

    private bool HasAny<T>() where T : IComponent
    {
        var query = EntityQueryEnumerator<T>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!EntityManager.IsQueuedForDeletion(uid))
                return true;
        }

        return false;
    }

    // Everyone alive who is some player's, those in critical condition too, and how many of them are on a station.
    private (int Total, int Aboard) CountCrew()
    {
        var total = 0;
        var aboard = 0;
        var query = AllEntityQuery<HumanoidProfileComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out _, out var mobStateComponent))
        {
            if (!IsPlayers(uid) || _formQuery.HasComp(uid) || _mobStateSystem.IsDead(uid, mobStateComponent))
                continue;

            total++;
            if (_stationSystem.GetOwningStation(uid) != null)
                aboard++;
        }

        return (total, aboard);
    }

    // One whose player lost connection still counts, or a dropped connection could lose the round. One that went into
    // cryosleep, which is a paused map, has left it, and one whose player is in something else is nobody.
    private bool IsPlayers(EntityUid uid)
    {
        if (_actorQuery.HasComp(uid))
            return true;

        return !Paused(uid) && _mindSystem.TryGetMind(uid, out _, out var mindComponent) &&
               mindComponent.UserId is { } userId &&
               (!_playerManager.TryGetSessionById(userId, out var session) || session.AttachedEntity == null);
    }

    // Sacs and pods come by the dozen, and would call the shuttle by themselves.
    private int CountFightersAboard()
    {
        var count = 0;
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if (formComponent.Form is not (KsFloodFormKind.Infector or KsFloodFormKind.Carrier) &&
                _formSystem.IsLiving(uid) && _stationSystem.GetOwningStation(uid) != null)
                count++;
        }

        return count;
    }
}
