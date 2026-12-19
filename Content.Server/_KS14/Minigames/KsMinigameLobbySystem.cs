using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Server._KS14.Minigames.Modifiers;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Administration;
using Content.Shared.Ghost;
using Content.Shared.GameTicking;
using Content.Shared.Popups;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Minigames;

/// <summary>
///     Minigame lobbies: creating, joining, leaving, locking, kicking, starting, ending and closing them. Every public
///         action takes the acting session, checks who may do it, and returns why it was refused (null on success), so
///         the window and the tests go through the same checks.
/// </summary>
public sealed partial class KsMinigameLobbySystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private KsMinigameOptionsSystem _options = default!;
    [Dependency] private KsMinigameModifierSystem _modifiers = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    private int _nextId = 1;
    private readonly Dictionary<ProtoId<KsMinigamePrototype>, int> _matchesStarted = new();

    /// <summary>When each player may next create a lobby of each type, for the cooldowns still running.</summary>
    private readonly Dictionary<(NetUserId User, ProtoId<KsMinigamePrototype> Type), TimeSpan> _createAllowedAt = new();

    /// <summary>How many creation cooldowns the system is still keeping, running or not yet swept.</summary>
    public int CreateCooldownCount => _createAllowedAt.Count;

    #region Queries

    public List<Entity<KsMinigameLobbyComponent>> GetLobbies()
    {
        var lobbies = new List<Entity<KsMinigameLobbyComponent>>();
        var query = EntityQueryEnumerator<KsMinigameLobbyComponent>();
        while (query.MoveNext(out var uid, out var lobby))
        {
            if (!EntityManager.IsQueuedForDeletion(uid))
                lobbies.Add((uid, lobby));
        }

        return lobbies;
    }

    public bool TryGetLobby(int id, out Entity<KsMinigameLobbyComponent> lobby)
    {
        foreach (var candidate in GetLobbies())
        {
            if (candidate.Comp.Id != id)
                continue;
            lobby = candidate;
            return true;
        }

        lobby = default;
        return false;
    }

    public bool TryGetLobbyOf(NetUserId user, out Entity<KsMinigameLobbyComponent> lobby)
    {
        foreach (var candidate in GetLobbies())
        {
            if (!candidate.Comp.Members.Contains(user))
                continue;
            lobby = candidate;
            return true;
        }

        lobby = default;
        return false;
    }

    public List<ICommonSession> GetMemberSessions(Entity<KsMinigameLobbyComponent> lobby)
    {
        var sessions = new List<ICommonSession>(lobby.Comp.Members.Count);
        foreach (var user in lobby.Comp.Members)
        {
            if (_playerManager.TryGetSessionById(user, out var session))
                sessions.Add(session);
        }

        return sessions;
    }

    /// <summary>Why this session cannot take part in minigames at all right now, or null.</summary>
    public KsPopupMessage? CanUse(ICommonSession session)
    {
        if (!_cfg.GetCVar(KsCCVars.MinigamesEnabled))
            return KsMinigameRefusals.Disabled;
        if (session.AttachedEntity is not { } attached || !HasComp<GhostComponent>(attached))
            return KsMinigameRefusals.NotGhost;
        return null;
    }

    /// <summary>Why this session cannot create a lobby right now, or null.</summary>
    public KsPopupMessage? CanCreate(ICommonSession session)
    {
        if (CanUse(session) is { } refusal)
            return refusal;
        if (_gameTicker.RunLevel != GameRunLevel.InRound)
            return KsMinigameRefusals.NotInRound;
        if (TryGetLobbyOf(session.UserId, out _))
            return KsMinigameRefusals.AlreadyInLobby;
        if (GetLobbies().Count >= _cfg.GetCVar(KsCCVars.MinigamesMaxLobbies))
            return KsMinigameRefusals.TooManyLobbies;
        return null;
    }

    /// <summary>
    ///     Why this player cannot create a lobby of this type right now: they created one too recently, or the type's open
    ///         lobbies are at its limit. Null if neither.
    /// </summary>
    public KsMinigameCreateBlock? GetCreateBlock(NetUserId user, KsMinigamePrototype prototype)
    {
        var full = prototype.MaxLobbies > 0 && GetLobbies().Count(lobby => lobby.Comp.Minigame == prototype.ID) >= prototype.MaxLobbies;
        TimeSpan? availableAt = null;
        if (_createAllowedAt.TryGetValue((user, prototype.ID), out var allowedAt))
        {
            if (allowedAt > _gameTiming.CurTime)
                availableAt = allowedAt;
            else
                _createAllowedAt.Remove((user, prototype.ID));
        }

        return full || availableAt != null ? new KsMinigameCreateBlock(full, availableAt) : null;
    }

    /// <summary>Why this session cannot create a lobby of this type right now, or null.</summary>
    public KsPopupMessage? CanCreate(ICommonSession session, ProtoId<KsMinigamePrototype> type)
    {
        if (CanCreate(session) is { } refusal)
            return refusal;
        if (!ProtoMan.TryIndex(type, out var prototype))
            return KsMinigameRefusals.UnknownType;
        if (GetCreateBlock(session.UserId, prototype) is not { } block)
            return null;

        // The cooldown is the player's own to wait out, so it is the one they hear first.
        if (block.AvailableAt is { } availableAt)
            return KsMinigameRefusals.CreateCooldown((int) Math.Ceiling((availableAt - _gameTiming.CurTime).TotalSeconds));
        return KsMinigameRefusals.TypeFull(prototype.MaxLobbies);
    }

    /// <summary>Why this lobby cannot start now (player count, then the type's own reasons), or null.</summary>
    public KsPopupMessage? CanStart(Entity<KsMinigameLobbyComponent> lobby)
    {
        var (min, max) = _options.GetLimits(lobby);
        if (lobby.Comp.Members.Count < min)
            return KsMinigameRefusals.TooFewPlayers(min);
        if (lobby.Comp.Members.Count > max)
            return KsMinigameRefusals.TooManyPlayers(max);

        var ev = new KsMinigameCanStartEvent(false, null);
        RaiseLocalEvent(lobby, ref ev);
        return ev.Cancelled ? ev.Reason ?? KsMinigameRefusals.NotGathering : null;
    }

    #endregion

    #region Actions by a player

    public KsPopupMessage? Create(ICommonSession session, ProtoId<KsMinigamePrototype> type, out Entity<KsMinigameLobbyComponent> lobby)
    {
        lobby = default;
        if (CanCreate(session, type) is { } refusal)
            return refusal;

        var prototype = ProtoMan.Index(type);
        if (prototype.CreateCooldown > TimeSpan.Zero)
            _createAllowedAt[(session.UserId, type)] = _gameTiming.CurTime + prototype.CreateCooldown;

        lobby = SpawnLobby(session, prototype);
        return null;
    }

    private Entity<KsMinigameLobbyComponent> SpawnLobby(ICommonSession session, KsMinigamePrototype prototype)
    {
        var uid = Spawn(prototype.LobbyEntity, MapCoordinates.Nullspace);
        var component = EnsureComp<KsMinigameLobbyComponent>(uid);
        component.Id = _nextId++;
        component.Minigame = prototype.ID;
        component.Host = session.UserId;
        component.Members.Add(session.UserId);
        component.Choices[session.UserId] = new Dictionary<string, string>();
        component.IdleCloseAt = _gameTiming.CurTime + prototype.IdleTimeout;
        var lobby = (uid, component);
        var created = new KsMinigameLobbyCreatedEvent(lobby);
        RaiseLocalEvent(ref created);
        Changed();
        return lobby;
    }

    public KsPopupMessage? Join(ICommonSession session, int lobbyId)
    {
        if (CanUse(session) is { } refusal)
            return refusal;
        if (TryGetLobbyOf(session.UserId, out _))
            return KsMinigameRefusals.AlreadyInLobby;
        if (!TryGetLobby(lobbyId, out var lobby))
            return KsMinigameRefusals.NoSuchLobby;
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return KsMinigameRefusals.NotGathering;
        if (lobby.Comp.Locked)
            return KsMinigameRefusals.Locked;
        if (lobby.Comp.Members.Count >= _options.GetLimits(lobby).Max)
            return KsMinigameRefusals.Full;

        lobby.Comp.Members.Add(session.UserId);
        lobby.Comp.Choices[session.UserId] = new Dictionary<string, string>();
        UpdateCountdown(lobby);
        Changed();
        return null;
    }

    /// <summary>Leaving during the game is a forfeit: the type hears <see cref="KsMinigameMemberLeftEvent"/>.</summary>
    public KsPopupMessage? Leave(ICommonSession session)
    {
        if (!TryGetLobbyOf(session.UserId, out var lobby))
            return KsMinigameRefusals.NotInLobby;

        RemoveMember(lobby, session.UserId, KsMinigameLeaveReason.Left);
        return null;
    }

    public KsPopupMessage? SetLocked(ICommonSession session, bool locked)
    {
        if (CheckHost(session, out var lobby) is { } refusal)
            return refusal;

        lobby.Comp.Locked = locked;
        Changed();
        return null;
    }

    /// <summary>The host kicks while gathering; an admin kicks in any phase.</summary>
    public KsPopupMessage? Kick(ICommonSession session, NetUserId target)
    {
        if (target == session.UserId || !TryGetLobbyOf(target, out var lobby))
            return KsMinigameRefusals.BadTarget;

        var admin = _adminManager.HasAdminFlag(session, AdminFlags.Admin);
        if (!admin)
        {
            if (CheckHost(session, out var hostLobby) is { } refusal)
                return refusal;
            if (hostLobby != lobby)
                return KsMinigameRefusals.NotHost;
        }

        RemoveMember(lobby, target, admin ? KsMinigameLeaveReason.Admin : KsMinigameLeaveReason.Kicked);
        return null;
    }

    public KsPopupMessage? TransferHost(ICommonSession session, NetUserId target)
    {
        if (CheckHost(session, out var lobby) is { } refusal)
            return refusal;
        if (target == session.UserId || !lobby.Comp.Members.Contains(target))
            return KsMinigameRefusals.BadTarget;

        lobby.Comp.Host = target;
        Changed();
        return null;
    }

    public KsPopupMessage? SetReady(ICommonSession session, bool ready)
    {
        if (CheckMember(session, out var lobby) is { } refusal)
            return refusal;
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return KsMinigameRefusals.NotGathering;

        // Repeating the current state changes nothing, so there is nothing to recompute or broadcast.
        if (!(ready ? lobby.Comp.Ready.Add(session.UserId) : lobby.Comp.Ready.Remove(session.UserId)))
            return null;

        UpdateCountdown(lobby);
        Changed();
        return null;
    }

    /// <summary>The host forces the countdown: the game starts after the short countdown, whatever the readiness.</summary>
    public KsPopupMessage? Start(ICommonSession session)
    {
        if (CheckHost(session, out var lobby) is { } refusal)
            return refusal;
        if (CanStart(lobby) is { } cannotStart)
            return cannotStart;
        ForceCountdown(lobby);
        return null;
    }

    private void ForceCountdown(Entity<KsMinigameLobbyComponent> lobby)
    {
        if (lobby.Comp.StartForced)
            return;

        lobby.Comp.StartForced = true;
        Hurry(lobby, ProtoMan.Index(lobby.Comp.Minigame));
        Changed();
    }

    public KsPopupMessage? SetSetting(ICommonSession session, string optionId, string? value)
    {
        if (CheckHost(session, out var lobby) is { } refusal)
            return refusal;
        if (_options.SetSetting(lobby, optionId, value) is { } optionRefusal)
            return optionRefusal;

        UpdateCountdown(lobby);
        Changed();
        return null;
    }

    public KsPopupMessage? SetChoice(ICommonSession session, string optionId, string? value)
    {
        if (CheckMember(session, out var lobby) is { } refusal)
            return refusal;
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return KsMinigameRefusals.NotGathering;
        if (_options.SetChoice(lobby, session.UserId, optionId, value) is { } optionRefusal)
            return optionRefusal;

        Changed();
        return null;
    }

    public KsPopupMessage? SetModifier(ICommonSession session, ProtoId<KsMinigameModifierPrototype> id, bool selected, float value)
    {
        if (CheckHost(session, out var lobby) is { } refusal)
            return refusal;
        if (_modifiers.SetModifier(lobby, id, selected, value) is { } modifierRefusal)
            return modifierRefusal;

        Changed();
        return null;
    }

    public KsPopupMessage? AdminClose(ICommonSession session, int lobbyId)
    {
        if (!_adminManager.HasAdminFlag(session, AdminFlags.Admin))
            return KsMinigameRefusals.NotAdmin;
        if (!TryGetLobby(lobbyId, out var lobby))
            return KsMinigameRefusals.NoSuchLobby;

        Close(lobby, KsMinigameCloseReason.Admin);
        return null;
    }

    #endregion

    #region Guards

    private KsPopupMessage? CheckMember(ICommonSession session, out Entity<KsMinigameLobbyComponent> lobby)
        => TryGetLobbyOf(session.UserId, out lobby) ? null : KsMinigameRefusals.NotInLobby;

    /// <summary>The session must be the host of its lobby, and the lobby still gathering.</summary>
    private KsPopupMessage? CheckHost(ICommonSession session, out Entity<KsMinigameLobbyComponent> lobby)
    {
        if (CheckMember(session, out lobby) is { } refusal)
            return refusal;
        if (lobby.Comp.Host != session.UserId)
            return KsMinigameRefusals.NotHost;
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return KsMinigameRefusals.NotGathering;
        return null;
    }

    #endregion

    #region Calls from a minigame type

    /// <summary>Removes a member and tells the type. Passes the host on, and closes the lobby if it empties.</summary>
    public void RemoveMember(Entity<KsMinigameLobbyComponent> lobby, NetUserId user, KsMinigameLeaveReason reason)
    {
        if (!lobby.Comp.Members.Remove(user))
            return;

        lobby.Comp.Choices.Remove(user);
        lobby.Comp.Ready.Remove(user);
        if (lobby.Comp.Host == user && lobby.Comp.Members.Count > 0)
            lobby.Comp.Host = lobby.Comp.Members[0];

        var ev = new KsMinigameMemberLeftEvent(user, reason, lobby.Comp.Phase);
        RaiseLocalEvent(lobby, ref ev);

        if (lobby.Comp.Members.Count == 0)
            Close(lobby, KsMinigameCloseReason.Empty);
        else
        {
            UpdateCountdown(lobby);
            Changed();
        }
    }

    /// <summary>
    ///     Starts the game now, skipping the countdown. The countdown and tests call it. Clears the ready state before
    ///         raising <see cref="KsMinigameStartedEvent"/>.
    /// </summary>
    public void BeginGame(Entity<KsMinigameLobbyComponent> lobby)
    {
        lobby.Comp.Ready.Clear();
        lobby.Comp.StartAt = null;
        lobby.Comp.StartForced = false;
        _matchesStarted.TryGetValue(lobby.Comp.Minigame, out var started);
        lobby.Comp.MatchNumber = started + 1;

        // The type may prefer its own pick for an unset option (the arena that fits the players) before the rest are rolled.
        var starting = new KsMinigameStartingEvent();
        RaiseLocalEvent(lobby, ref starting);
        _options.ResolveRandoms(lobby);
        _modifiers.ResolveRandom(lobby);
        lobby.Comp.Phase = KsMinigamePhase.InGame;
        var ev = new KsMinigameStartedEvent();
        RaiseLocalEvent(lobby, ref ev);

        // A start the type refused (it closed the lobby) does not use up a match number.
        if (!EntityManager.IsQueuedForDeletion(lobby))
            _matchesStarted[lobby.Comp.Minigame] = started + 1;

        Changed();
    }

    /// <summary>The game is over: shows the result and closes the lobby after the type's end delay.</summary>
    public void EndGame(Entity<KsMinigameLobbyComponent> lobby, KsPopupMessage result)
    {
        if (lobby.Comp.Phase != KsMinigamePhase.InGame)
            return;

        lobby.Comp.Phase = KsMinigamePhase.Ending;
        lobby.Comp.Result = result;
        lobby.Comp.CloseAt = _gameTiming.CurTime + ProtoMan.Index(lobby.Comp.Minigame).EndDelay;
        Changed();
    }

    /// <summary>Sets the line the lobby window shows while the game runs; null clears it.</summary>
    public void SetStatus(Entity<KsMinigameLobbyComponent> lobby, KsPopupMessage? status)
    {
        lobby.Comp.Status = status;
        Changed();
    }

    /// <summary>Closes the lobby: the type undoes its setup, then the lobby is deleted. Closing twice does nothing.</summary>
    public void Close(Entity<KsMinigameLobbyComponent> lobby, KsMinigameCloseReason reason)
    {
        if (EntityManager.IsQueuedForDeletion(lobby))
            return;

        var ev = new KsMinigameClosingEvent(reason);
        RaiseLocalEvent(lobby, ref ev);
        TellMembersWhy(lobby, reason);
        lobby.Comp.Members.Clear();
        lobby.Comp.Choices.Clear();
        lobby.Comp.Ready.Clear();
        QueueDel(lobby);
        Changed();
    }

    /// <summary>
    ///     Members hear why their lobby went when it was not their own doing. Not for an empty lobby (nobody is left), a
    ///         round restart (everything goes) or a finished game (the result was announced).
    /// </summary>
    private void TellMembersWhy(Entity<KsMinigameLobbyComponent> lobby, KsMinigameCloseReason reason)
    {
        var message = reason switch
        {
            KsMinigameCloseReason.Idle => KsMinigameRefusals.ClosedIdle,
            KsMinigameCloseReason.StartFailed => KsMinigameRefusals.ClosedStartFailed,
            KsMinigameCloseReason.Admin => KsMinigameRefusals.ClosedByAdmin,
            _ => (KsPopupMessage?) null,
        };
        if (message is not { } closeMessage)
            return;

        TellMembers(lobby, closeMessage);
    }

    private void TellMembers(Entity<KsMinigameLobbyComponent> lobby, KsPopupMessage message)
    {
        foreach (var session in GetMemberSessions(lobby))
        {
            _popupSystem.PopupCursor(message, session, PopupType.Medium);
        }
    }

    #endregion

    private void Changed()
    {
        var ev = new KsMinigameLobbiesChangedEvent();
        RaiseLocalEvent(ref ev);
    }
}
