using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Runtime.InteropServices;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.GhostRespawn;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Body.Components;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Polymorph;
using Content.Shared.Popups;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.GhostRespawn;

/*
    The reason why the ghost's mind's MindComponent.TimeOfDeath isn't used is because
        i don't trust it and i think it's a liability.

    Also because the respawn timer is only relative to your *first* 'death' (after your last respawn, if any);
        so if you take a ghostrole and die/suicide/whatever in it, your respawn timer will be unaffected.
*/

/// <summary>
///     Lets a dead player's ghost respawn once a timer is up.
/// </summary>
/// <remarks>
///     Two extension points, so rules and other systems can shape respawning without this system knowing about them:
///     <list type="bullet">
///         <item><see cref="KsRefreshGhostRespawnSettingsEvent"/> replaces the cvar-driven <see cref="Settings"/>
///             (<see cref="KsGhostRespawnOverrideRuleComponent"/> does it from YAML).</item>
///         <item><see cref="KsCanGhostRespawnEvent"/> refuses a respawn whose timer is up, with a reason the ghost is
///             shown.</item>
///     </list>
/// </remarks>
public sealed partial class GhostRespawnSystem : SharedGhostRespawnSystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private MindSystem _mindSystem = default!;
    [Dependency] private PopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsGhostRespawnBodyComponent> _bodyQuery = default!;

    /// <summary>
    ///     Penalty to be added to respawn time for each player. Like the rest of what is remembered here, by user and
    ///         not by session: a session ends with its connection.
    /// </summary>
    private readonly Dictionary<NetUserId, TimeSpan> _penalties = [];
    /// <summary>
    ///     Time at which a player may respawn.
    /// </summary>
    private readonly Dictionary<NetUserId, TimeSpan> _respawnTimes = [];
    /// <summary>
    ///     What last refused a pending player's respawn, as it was sent; no entry while nothing does.
    /// </summary>
    private readonly Dictionary<NetUserId, GhostRespawnGate> _gates = [];
    /// <summary>
    ///     Scratch list for <see cref="Update"/>.
    /// </summary>
    private readonly List<NetUserId> _gatesToRecheck = [];

    /// <summary>
    ///     The settings as the cvars give them, before <see cref="KsRefreshGhostRespawnSettingsEvent"/>.
    /// </summary>
    private GhostRespawnSettings _cvarSettings;

    /// <summary>
    ///     What <see cref="Settings"/>' enabled state was last sent to clients as, where it differs from the cvar.
    /// </summary>
    private bool? _sentEnabledOverride;

    /// <summary>
    ///     The settings in effect: the cvars, with whatever <see cref="KsRefreshGhostRespawnSettingsEvent"/> handlers
    ///         replaced. Updated by <see cref="RefreshSettings"/>.
    /// </summary>
    public GhostRespawnSettings Settings { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.GhostRespawnEnabled, x => SetCvarSettings(_cvarSettings with { Enabled = x }), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.GhostRespawnAlwaysStartTimer, x => SetCvarSettings(_cvarSettings with { AlwaysStartTimer = x }), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.GhostRespawnCooldownSeconds, x => SetCvarSettings(_cvarSettings with { Cooldown = TimeSpan.FromSeconds(x) }), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.GhostRespawnPenaltySeconds, x => SetCvarSettings(_cvarSettings with { Penalty = TimeSpan.FromSeconds(x) }), invokeImmediately: true);

        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gates.Count == 0)
            return;

        // A gate that said when it opens is asked again then; anything else that changes it calls RefreshGates.
        var curTime = _gameTiming.CurTime;
        _gatesToRecheck.Clear();
        foreach (var (userId, gate) in _gates)
        {
            if (gate.OpensAt is { } opensAt && opensAt <= curTime)
                _gatesToRecheck.Add(userId);
        }

        foreach (var userId in _gatesToRecheck)
            RefreshGate(userId);
    }

    [Pure]
    public bool IsSessionPendingRespawn(ICommonSession session)
        => _respawnTimes.ContainsKey(session.UserId);

    [Pure]
    public bool IsEntityTrackingThisSessionsDeath(EntityUid uid, ICommonSession session)
        => TryGetTrackedUser(uid, out var trackedUserId) && session.UserId == trackedUserId;

    /// <summary>
    ///     The penalty the session's next death adds to its cooldown, from the respawns it has taken.
    /// </summary>
    [Pure]
    public TimeSpan GetPenalty(ICommonSession session)
        => _penalties.GetValueOrDefault(session.UserId);

    /// <summary>
    ///     When the session's respawn timer is up, if one is pending.
    /// </summary>
    [Pure]
    public TimeSpan? GetRespawnTime(ICommonSession session)
        => _respawnTimes.TryGetValue(session.UserId, out var time) ? time : null;

    /// <summary>
    ///     What refuses the session's respawn regardless of its timer, asking <see cref="KsCanGhostRespawnEvent"/>
    ///         now; null if nothing does.
    /// </summary>
    [Pure]
    public GhostRespawnGate? GetGate(ICommonSession session)
    {
        var ev = new KsCanGhostRespawnEvent(session);
        RaiseLocalEvent(ref ev);
        return ev.ToGate();
    }

    /// <summary>
    ///     The player whose death <paramref name="uid"/> is tracking, if it is anyone's original body.
    /// </summary>
    private bool TryGetTrackedUser(EntityUid uid, [NotNullWhen(true)] out NetUserId? userId)
    {
        userId = _bodyQuery.TryComp(uid, out var bodyComponent) && bodyComponent.LifeStage <= ComponentLifeStage.Running
            ? bodyComponent.UserId
            : null;

        return userId != null;
    }

    /// <summary>
    ///     Makes <paramref name="uid"/> the one body that tracks the player: what becomes of one they had before is no
    ///         longer their life or death.
    /// </summary>
    private void TrackBody(EntityUid uid, NetUserId userId)
    {
        var bodyEnumerator = AllEntityQuery<KsGhostRespawnBodyComponent>();
        while (bodyEnumerator.MoveNext(out var otherUid, out var otherComponent))
        {
            if (otherUid != uid && otherComponent.UserId == userId)
                RemCompDeferred(otherUid, otherComponent);
        }

        // One deferred for removal this tick is shut down, and would stay so.
        if (_bodyQuery.TryComp(uid, out var oldComponent) && oldComponent.LifeStage > ComponentLifeStage.Running)
            RemComp(uid, oldComponent);

        EnsureComp<KsGhostRespawnBodyComponent>(uid).UserId = userId;
    }

    private void SetCvarSettings(GhostRespawnSettings settings)
    {
        _cvarSettings = settings;
        RefreshSettings();
    }

    /// <summary>
    ///     Works <see cref="Settings"/> out again from the cvars and <see cref="KsRefreshGhostRespawnSettingsEvent"/>.
    ///         Call it whenever a contribution to that event changes. A changed cooldown moves every pending timer by
    ///         the difference; a changed penalty applies from the next respawn.
    /// </summary>
    public void RefreshSettings()
    {
        var ev = new KsRefreshGhostRespawnSettingsEvent(_cvarSettings);
        RaiseLocalEvent(ref ev);

        var oldSettings = Settings;
        Settings = ev.Settings;

        if (Settings.Cooldown != oldSettings.Cooldown)
            ShiftPendingTimers(Settings.Cooldown - oldSettings.Cooldown);

        // Clients read the replicated cvar, so they're only told about an enabled state that differs from it.
        bool? enabledOverride = Settings.Enabled == _cvarSettings.Enabled ? null : Settings.Enabled;
        if (enabledOverride != _sentEnabledOverride)
        {
            _sentEnabledOverride = enabledOverride;
            RaiseNetworkEvent(new GhostRespawnEnabledMessage(enabledOverride));
        }
    }

    private void ShiftPendingTimers(TimeSpan delta)
    {
        foreach (var userId in _respawnTimes.Keys)
        {
            ref var respawnTime = ref CollectionsMarshal.GetValueRefOrNullRef(_respawnTimes, userId);
            respawnTime += delta;

            SendRespawnTime(userId, respawnTime);
        }
    }

    /// <summary>
    ///     Asks <see cref="KsCanGhostRespawnEvent"/> again for every pending player who is connected and tells those
    ///         whose answer changed. Call it when something a <see cref="KsCanGhostRespawnEvent"/> handler reads changes.
    /// </summary>
    public void RefreshGates()
    {
        foreach (var userId in _respawnTimes.Keys)
            RefreshGate(userId);
    }

    private void RefreshGate(NetUserId userId)
    {
        // Nobody to ask about or tell. Asked again when they are back.
        if (!TryGetConnectedSession(userId, out var session))
        {
            _gates.Remove(userId);
            return;
        }

        if (!_respawnTimes.TryGetValue(userId, out var respawnTime) || !UpdateGate(session))
            return;

        SendRespawnTime(userId, respawnTime);
    }

    /// <summary>
    ///     Stores what refuses the session's respawn now. True if that changed.
    /// </summary>
    private bool UpdateGate(ICommonSession session)
    {
        var gate = GetGate(session);
        var hadGate = _gates.TryGetValue(session.UserId, out var oldGate);

        if (gate is { } newGate)
        {
            _gates[session.UserId] = newGate;
            return !hadGate || oldGate != newGate;
        }

        return _gates.Remove(session.UserId);
    }

    /// <summary>
    ///     Starts the player's respawn timer from now, and tells them if they are connected.
    /// </summary>
    private void StartRespawnTimer(NetUserId userId)
    {
        var respawnTime = _gameTiming.CurTime + Settings.Cooldown + _penalties.GetValueOrDefault(userId);

        _respawnTimes[userId] = respawnTime;
        if (TryGetConnectedSession(userId, out var session))
            UpdateGate(session);

        SendRespawnTime(userId, respawnTime);
    }

    private void ClearRespawnTimer(NetUserId userId)
    {
        _respawnTimes.Remove(userId);
        _gates.Remove(userId);
        SendRespawnTime(userId, null);
    }

    private bool TryGetConnectedSession(NetUserId userId, [NotNullWhen(true)] out ICommonSession? session)
        => _playerManager.TryGetSessionById(userId, out session) && session.Status != SessionStatus.Disconnected;

    /// <summary>
    ///     Whether the player can be attached to a body. One still connecting has a session to send to, but no body yet.
    /// </summary>
    private bool IsInGame(NetUserId userId)
        => _playerManager.TryGetSessionById(userId, out var session) && session.Status == SessionStatus.InGame;

    /// <summary>
    ///     Sends the player their respawn time, and whatever gate holds it back, unless they are disconnected: there is
    ///         no channel to send on, and the stored time is resent when they reach
    ///         <see cref="SessionStatus.InGame"/> again.
    /// </summary>
    private void SendRespawnTime(NetUserId userId, TimeSpan? time)
    {
        if (!TryGetConnectedSession(userId, out var session))
            return;

        GhostRespawnGate? gate = time != null && _gates.TryGetValue(userId, out var storedGate) ? storedGate : null;
        RaiseNetworkEvent(new GhostRespawnTimeMessage(time, gate), session);
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        // Reset ghostrespawn time for everyphono
        RaiseNetworkEvent(new GhostRespawnTimeMessage(null));

        _penalties.Clear();
        _respawnTimes.Clear();
        _gates.Clear();

        var bodyEnumerator = AllEntityQuery<KsGhostRespawnBodyComponent>();
        while (bodyEnumerator.MoveNext(out var bodyUid, out var bodyComponent))
            RemCompDeferred(bodyUid, bodyComponent);
    }

    [SubscribeLocalEvent]
    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        // A temporary body is a game piece, not the player's life: leaving or losing it is no death.
        if (HasComp<KsTemporaryBodyComponent>(args.Entity))
            return;

        if (_respawnTimes.ContainsKey(args.Player.UserId) ||
            !TryComp<MobStateComponent>(args.Entity, out var mobStateComponent))
            return;

        if (!TerminatingOrDeleted(args.Entity))
            TrackBody(args.Entity, args.Player.UserId);

        // you can't just ghost out of it while alive (well unless the cvar allows it)
        // A dropped connection is no ghosting either: they come back to this body, and a timer from now would already
        //     be up when they die in it.
        if ((!Settings.AlwaysStartTimer || args.Player.Status == SessionStatus.Disconnected) &&
            !IsEligibleForRespawn(args.Entity, mobStateComponent.CurrentState))
            return;

        StartRespawnTimer(args.Player.UserId);
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        // Neither a temporary body's death nor its revival touches the player's timer.
        if (HasComp<KsTemporaryBodyComponent>(args.Target))
            return;

        // If the player has died in their original body, start the respawn tracker for it.
        if (IsEligibleForRespawn(args.Target, args.NewMobState))
        {
            if (!_playerManager.TryGetSessionByEntity(args.Target, out var attachedSession))
            {
                StartTimerOfAbsentPlayer(args.Target);
                return;
            }

            if (_respawnTimes.ContainsKey(attachedSession.UserId))
                return;

            StartRespawnTimer(attachedSession.UserId);

            if (!TerminatingOrDeleted(args.Target))
                TrackBody(args.Target, attachedSession.UserId);

            return;
        }

        // Otherwise if they are now alive in their original body after dying a valid death, cancel respawn.
        if (!TryGetTrackedUser(args.Target, out var userId))
            return;

        ClearRespawnTimer(userId.Value);

        // They were in it when they left, and nothing tracks it again until they are back.
        if (!IsInGame(userId.Value))
            return;

        RemCompDeferred<KsGhostRespawnBodyComponent>(args.Target);
    }

    /// <summary>
    ///     A body the mind of a player who isn't in the game is moved to is theirs from then on. One who is in the game has
    ///         theirs tracked when they leave it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMindGotAdded(Entity<MindComponent> entity, ref MindGotAddedEvent args)
    {
        var bodyUid = args.Container.Owner;
        if (entity.Comp.UserId is not { } userId ||
            _respawnTimes.ContainsKey(userId) ||
            IsInGame(userId) ||
            !HasComp<MobStateComponent>(bodyUid) ||
            HasComp<KsTemporaryBodyComponent>(bodyUid) ||
            TerminatingOrDeleted(bodyUid))
        {
            return;
        }

        TrackBody(bodyUid, userId);
    }

    /// <summary>
    ///     A form's death that gives its player their own body back is not theirs, unless that body came back dead.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTrackedBodyPolymorphed(Entity<KsGhostRespawnBodyComponent> entity, ref PolymorphedEvent args)
    {
        if (!args.IsRevert ||
            !TryGetTrackedUser(entity.Owner, out var userId) ||
            !_respawnTimes.ContainsKey(userId.Value) ||
            !_mindSystem.TryGetMind(userId.Value, out _, out var mindComponent) ||
            mindComponent.OwnedEntity != args.NewEntity ||
            !TryComp<MobStateComponent>(args.NewEntity, out var mobStateComponent))
        {
            return;
        }

        if (!IsEligibleForRespawn(args.NewEntity, mobStateComponent.CurrentState))
            ClearRespawnTimer(userId.Value);

        TrackBody(args.NewEntity, userId.Value);
    }

    // Before the mind leaves it for a ghost, which is what tells whose it is.
    [SubscribeLocalEvent(before: [typeof(MindSystem)])]
    private void OnTrackedBodyTerminating(Entity<KsGhostRespawnBodyComponent> entity, ref EntityTerminatingEvent args)
    {
        StartTimerOfAbsentPlayer(entity.Owner);
    }

    /// <summary>
    ///     Starts the timer of the player whose body has just died or gone, if they are not in the game: they have no session
    ///         attached to say so, and may have no body to come back to and ghost out of.
    /// </summary>
    private void StartTimerOfAbsentPlayer(EntityUid bodyUid)
    {
        if (!TryGetTrackedUser(bodyUid, out var userId) ||
            _respawnTimes.ContainsKey(userId.Value) ||
            IsInGame(userId.Value) ||
            !IsStillBodyOf(bodyUid, userId.Value))
        {
            return;
        }

        StartRespawnTimer(userId.Value);
    }

    /// <summary>
    ///     Whether the player's life is still this body, and not a clone or a ghost they have moved on to. Gibbing leaves
    ///         their mind in the brain by the time the body goes.
    /// </summary>
    private bool IsStillBodyOf(EntityUid bodyUid, NetUserId userId)
    {
        return _mindSystem.TryGetMind(userId, out _, out var mindComponent) &&
               mindComponent.OwnedEntity is { } ownedUid &&
               (ownedUid == bodyUid || HasComp<BrainComponent>(ownedUid));
    }

    private bool IsEligibleForRespawn(EntityUid uid, MobState state)
    {
        if (TerminatingOrDeleted(uid))
            return true;

        return state == MobState.Dead;
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.InGame)
            return;

        if (_sentEnabledOverride != null)
            RaiseNetworkEvent(new GhostRespawnEnabledMessage(_sentEnabledOverride), args.Session);

        if (!_respawnTimes.TryGetValue(args.Session.UserId, out var time))
            return;

        // Gates aren't kept up to date for the disconnected.
        UpdateGate(args.Session);
        SendRespawnTime(args.Session.UserId, time);
    }

    [SubscribeNetworkEvent]
    private void OnActMessage(GhostRespawnActMessage message, EntitySessionEventArgs args)
    {
        if (!Settings.Enabled)
            return;

        var session = args.SenderSession;
        if (!_respawnTimes.TryGetValue(session.UserId, out var respawnTime) ||
            _gameTiming.CurTime < respawnTime)
            return;

        // Refused for now: nothing is charged, and the ghost is told why (its button may have been a tick behind).
        if (GetGate(session) is { } gate)
        {
            RefreshGate(session.UserId);

            if (session.AttachedEntity is { } attachedUid)
                _popupSystem.PopupEntity(KsPopupMessage.Create(gate.Reason), attachedUid, attachedUid, type: PopupType.MediumCaution);

            return;
        }

        if (_mindSystem.TryGetMind(session, out _, out var mindComponent) &&
            mindComponent.PreventGhosting)
        {
            // Tell them they can't ghost and thus can't respawn
            if (session.AttachedEntity is { } attachedUid)
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-ghost-respawn-popup-ghostingblocked"), attachedUid, attachedUid, type: PopupType.MediumCaution);

            return;
        }

        ref var penalty = ref CollectionsMarshal.GetValueRefOrAddDefault(_penalties, session.UserId, out _);
        penalty += Settings.Penalty;

        ClearRespawnTimer(session.UserId);

        _gameTicker.Respawn(session);
    }
}
