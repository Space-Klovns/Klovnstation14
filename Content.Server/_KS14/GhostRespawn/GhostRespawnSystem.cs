using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Runtime.InteropServices;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.Popups;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.GhostRespawn;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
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

    /// <param name="Time">When the player may respawn.</param>
    /// <param name="BodyUid">The body whose loss started the timer. May be gone, or invalid if none did.</param>
    /// <param name="LeftAliveAt">When they left that body, if they left it alive.</param>
    private record struct PendingRespawn(TimeSpan Time, EntityUid BodyUid, GameTick? LeftAliveAt);

    /// <summary>
    ///     Penalty to be added to respawn time for each player. Like the rest of what is remembered here, by user and
    ///         not by session: a session ends with its connection.
    /// </summary>
    private readonly Dictionary<NetUserId, TimeSpan> _penalties = [];
    /// <summary>
    ///     The running timers.
    /// </summary>
    private readonly Dictionary<NetUserId, PendingRespawn> _pendingRespawns = [];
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
        => _pendingRespawns.ContainsKey(session.UserId);

    [Pure]
    public bool IsEntityTrackingThisSessionsDeath(EntityUid uid, ICommonSession session)
        => _pendingRespawns.TryGetValue(session.UserId, out var pending) && pending.BodyUid == uid && !Deleted(uid);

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
        => _pendingRespawns.TryGetValue(session.UserId, out var pending) ? pending.Time : null;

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
        foreach (var userId in _pendingRespawns.Keys)
        {
            ref var pending = ref CollectionsMarshal.GetValueRefOrNullRef(_pendingRespawns, userId);
            pending.Time += delta;

            SendRespawnTime(userId, pending.Time);
        }
    }

    /// <summary>
    ///     Asks <see cref="KsCanGhostRespawnEvent"/> again for every pending player who is connected and tells those
    ///         whose answer changed. Call it when something a <see cref="KsCanGhostRespawnEvent"/> handler reads changes.
    /// </summary>
    public void RefreshGates()
    {
        foreach (var userId in _pendingRespawns.Keys)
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

        if (!_pendingRespawns.TryGetValue(userId, out var pending) || !UpdateGate(session))
            return;

        SendRespawnTime(userId, pending.Time);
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
    ///     Starts the player's respawn timer from now, for the loss of <paramref name="bodyUid"/>, and tells them if they
    ///         are connected. One already running stays as it is: only the first loss since the last respawn counts.
    /// </summary>
    private void StartRespawnTimer(NetUserId userId, EntityUid bodyUid, GameTick? leftAliveAt = null)
    {
        if (_pendingRespawns.ContainsKey(userId))
            return;

        var respawnTime = _gameTiming.CurTime + Settings.Cooldown + _penalties.GetValueOrDefault(userId);

        _pendingRespawns[userId] = new PendingRespawn(respawnTime, bodyUid, leftAliveAt);
        if (TryGetConnectedSession(userId, out var session))
            UpdateGate(session);

        SendRespawnTime(userId, respawnTime);
    }

    private void ClearRespawnTimer(NetUserId userId)
    {
        if (!_pendingRespawns.Remove(userId))
            return;

        _gates.Remove(userId);
        SendRespawnTime(userId, null);
    }

    private bool TryGetConnectedSession(NetUserId userId, [NotNullWhen(true)] out ICommonSession? session)
        => _playerManager.TryGetSessionById(userId, out session) && session.Status != SessionStatus.Disconnected;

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

    // After the minds are wiped, which takes the absent out of their bodies.
    [SubscribeLocalEvent(after: [typeof(MindSystem)])]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        // Reset ghostrespawn time for everyphono
        RaiseNetworkEvent(new GhostRespawnTimeMessage(null));

        _penalties.Clear();
        _pendingRespawns.Clear();
        _gates.Clear();
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.InGame)
            return;

        if (_sentEnabledOverride != null)
            RaiseNetworkEvent(new GhostRespawnEnabledMessage(_sentEnabledOverride), args.Session);

        if (!_pendingRespawns.TryGetValue(args.Session.UserId, out var pending))
            return;

        // Gates aren't kept up to date for the disconnected.
        UpdateGate(args.Session);
        SendRespawnTime(args.Session.UserId, pending.Time);
    }

    [SubscribeNetworkEvent]
    private void OnActMessage(GhostRespawnActMessage message, EntitySessionEventArgs args)
    {
        if (!Settings.Enabled)
            return;

        var session = args.SenderSession;
        if (!_pendingRespawns.TryGetValue(session.UserId, out var pending) ||
            _gameTiming.CurTime < pending.Time)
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

        // In the lobby, or watching for want of a job. Leaving a corpse has started a timer, a body long gone hasn't, and
        //     whoever doesn't go on to play needs one to ever respawn. A new character stops it.
        if (!IsLivingBody(session.AttachedEntity))
            StartRespawnTimer(session.UserId, EntityUid.Invalid);
    }
}
