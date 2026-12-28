using Robust.Server.Player;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Map;
using System.Linq;
using Content.Server._KS14.Chat;
using Content.Server._KS14.Minigames.Celebration;
using Content.Server._KS14.Minigames.CharacterCopy;
using Content.Server._KS14.Minigames.Modifiers;
using Content.Server._KS14.Minigames.Notice;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Server.Damage.Systems;
using Content.Server.Mind;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Systems;
using Content.Shared.Tiles;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>
///     A deathmatch's match: starting it (arena, clones, minds), judging who is left, ending it and cleaning up.
///         What the lobby offers is in <c>Options</c>, how players drop out in <c>Elimination</c>.
/// </summary>
public sealed partial class KsDeathmatchSystem : EntitySystem
{
    [Dependency] private KsMinigameLobbySystem _lobbies = default!;
    [Dependency] private KsMinigameOptionsSystem _options = default!;
    [Dependency] private KsMinigameModifierSystem _modifiers = default!;
    [Dependency] private KsMinigameLobbyNoticeSystem _notices = default!;
    [Dependency] private KsMinigameCelebrationSystem _celebration = default!;
    [Dependency] private KsDeathmatchArenaSystem _arenas = default!;
    [Dependency] private KsCharacterCopySystem _characterCopies = default!;
    [Dependency] private KsTemporaryBodySystem _bodies = default!;
    [Dependency] private MindSystem _mindSystem = default!;
    [Dependency] private GodmodeSystem _godmode = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private ProtectedGridSystem _protectedGrid = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    private static readonly LocId ResultTimeUp = "ks-deathmatch-result-time-up";
    private static readonly LocId ResultWinner = "ks-deathmatch-result-winner";
    private static readonly LocId ResultDraw = "ks-deathmatch-result-draw";
    private static readonly LocId NoticeWinner = "ks-deathmatch-notice-winner";
    private static readonly LocId RandomMapName = "ks-minigames-random";
    private static readonly LocId NoticeNoWinner = "ks-deathmatch-notice-no-winner";
    private static readonly SoundSpecifier StartSound = new SoundPathSpecifier("/Audio/_KS14/GhostSounds/bloop.ogg");

    [SubscribeLocalEvent]
    private void OnStarted(Entity<KsDeathmatchComponent> entity, ref KsMinigameStartedEvent args)
    {
        var lobby = (entity.Owner, Comp<KsMinigameLobbyComponent>(entity));
        var sessions = _lobbies.GetMemberSessions(lobby);

        var map = ResolveMap(lobby);
        if (map == null || _arenas.Load(map, entity) is not { } arena)
        {
            _lobbies.Close(lobby, KsMinigameCloseReason.StartFailed);
            return;
        }

        entity.Comp.Arena = arena;
        entity.Comp.Map = map.ID;
        var spawns = _arenas.GetSpawns(arena);
        if (spawns.Count == 0)
        {
            Log.Error($"The deathmatch map {map.ID} has no spawn points");
            _lobbies.Close(lobby, KsMinigameCloseReason.StartFailed);
            return;
        }

        // Modifiers' arena effects go on before the players, so the minefield avoids spawn points, not players.
        _modifiers.ApplyToArena(lobby, arena);
        if (_options.GetSetting(lobby, ProtectedArenaOption) != ProtectedArenaOff)
            LockArenaGrids(arena);

        // A player that cannot be sent in (a ghost that stopped being one) is left out, with the others dealt on.
        for (var index = 0; index < sessions.Count; index++)
        {
            TryEnter(entity, lobby, sessions[index], map, spawns[index % spawns.Count]);
        }

        if (entity.Comp.Players.Count < map.MinPlayers)
        {
            _lobbies.Close(lobby, KsMinigameCloseReason.StartFailed);
            return;
        }

        entity.Comp.Phase = KsDeathmatchPhase.Running;
        entity.Comp.EndsAt = _gameTiming.CurTime + map.TimeLimit;
        UpdateStatus((entity, entity.Comp));
        _audioSystem.PlayGlobal(StartSound, ParticipantFilter(entity.Comp), recordReplay: true);
    }

    /// <summary>A random arena prefers one made for this many players; a chosen arena is left alone.</summary>
    [SubscribeLocalEvent]
    private void OnStarting(Entity<KsDeathmatchComponent> entity, ref KsMinigameStartingEvent args)
    {
        var lobbyComponent = Comp<KsMinigameLobbyComponent>(entity);
        var lobby = (entity.Owner, lobbyComponent);
        if (_options.GetSetting(lobby, MapOption) != null)
            return;

        var all = GetMaps(new Dictionary<string, string>());
        var fitting = all.FindAll(map => map.MaxPlayers >= lobbyComponent.Members.Count);
        var pick = fitting.Count > 0 ? _random.Pick(fitting) : all.MaxBy(map => map.MaxPlayers);
        if (pick != null)
            _options.SetSetting(lobby, MapOption, pick.ID);
    }

    /// <summary>The arena to play in: the one chosen or resolved before the start.</summary>
    private KsDeathmatchMapPrototype? ResolveMap(Entity<KsMinigameLobbyComponent> lobby)
        => _options.GetSetting(lobby, MapOption) is { } chosen && ProtoMan.TryIndex<KsDeathmatchMapPrototype>(chosen, out var map)
            ? map
            : null;

    private void TryEnter(
        Entity<KsDeathmatchComponent> entity,
        Entity<KsMinigameLobbyComponent> lobby,
        ICommonSession session,
        KsDeathmatchMapPrototype map,
        EntityCoordinates spawn)
    {
        if (!IsGhost(session))
            return;

        var loadout = ResolveLoadout(lobby, session.UserId, map);
        var rules = ProtoMan.Index(lobby.Comp.Minigame).CharacterCopy;
        var clone = _characterCopies.Spawn(session, spawn, rules, loadout.Gear);

        var player = EnsureComp<KsDeathmatchPlayerComponent>(clone);
        player.Lobby = entity;
        player.User = session.UserId;
        // Out of the round: what the clone says would only bury the round's chat in the admin log.
        EnsureComp<KsNoChatLogsComponent>(clone);

        _modifiers.ApplyToPlayer(lobby, clone);

        if (!_bodies.Enter(session, clone))
        {
            QueueDel(clone);
            return;
        }

        entity.Comp.Players.Add(new KsDeathmatchEntry(session.UserId, MetaData(clone).EntityName, clone));
    }

    /// <summary>Whether the session is a ghost that is also its mind's current entity: the one a match can lend a body to.</summary>
    private bool IsGhost(ICommonSession session)
    {
        return session.AttachedEntity is { } entity
               && HasComp<GhostComponent>(entity)
               && _mindSystem.TryGetMind(session, out _, out var mind)
               && mind.CurrentEntity == entity;
    }

    private KsDeathmatchLoadoutPrototype ResolveLoadout(
        Entity<KsMinigameLobbyComponent> lobby,
        NetUserId user,
        KsDeathmatchMapPrototype map)
    {
        var chosen = _options.GetChoice(lobby, user, LoadoutOption);
        if (chosen != null
            && ProtoMan.TryIndex<KsDeathmatchLoadoutPrototype>(chosen, out var loadout)
            && (_modifiers.IsSelected(lobby, AnyLoadoutModifier) || map.Loadouts.Contains(loadout.ID)))
            return loadout;

        return ProtoMan.Index(_random.Pick(map.Loadouts));
    }

    /// <summary>A member who leaves or disconnects is out, as if they had died.</summary>
    [SubscribeLocalEvent]
    private void OnMemberLeft(Entity<KsDeathmatchComponent> entity, ref KsMinigameMemberLeftEvent args)
    {
        // A disconnected session cannot be attached to its ghost again.
        var reason = args.Reason == KsMinigameLeaveReason.Disconnected
            ? KsTemporaryBodyReleaseReason.SessionDetached
            : KsTemporaryBodyReleaseReason.Requested;
        Eliminate(entity, args.User, reason);
    }

    [SubscribeLocalEvent]
    private void OnClosing(Entity<KsDeathmatchComponent> entity, ref KsMinigameClosingEvent args)
    {
        // A round restart deletes everything right after: nobody is given a ghost back at that point.
        if (args.Reason == KsMinigameCloseReason.RoundRestart)
        {
            Forget(entity.Comp);
            return;
        }

        CleanUp(entity);
    }

    // The backstop for a lobby entity that is deleted without going through Close.
    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsDeathmatchComponent> entity, ref ComponentShutdown args)
    {
        CleanUp(entity);
    }

    /// <summary>Returns every remaining player to their ghost, takes spectators out, and deletes the arena.</summary>
    private void CleanUp(Entity<KsDeathmatchComponent> entity)
    {
        entity.Comp.Phase = KsDeathmatchPhase.Over;
        foreach (var entry in entity.Comp.Players.ToArray())
        {
            Eliminate(entity, entry.User, KsTemporaryBodyReleaseReason.Requested);
        }

        if (entity.Comp.Arena is { } arena)
            _arenas.Delete(arena);

        // Those the arena did not take with it, which had got off its map.
        DeleteStrandedClones(entity.Comp);

        Forget(entity.Comp);
    }

    private static void Forget(KsDeathmatchComponent component)
    {
        component.Phase = KsDeathmatchPhase.Over;
        component.Arena = null;
        component.Map = null;
        component.Players.Clear();
    }

    /// <summary>The host's "Protected arena" toggle: locks every grid of the arena so no explosion tears a tile.</summary>
    private void LockArenaGrids(EntityUid arena)
    {
        var query = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var gridUid, out _, out var transform))
        {
            if (transform.MapUid == arena)
                _protectedGrid.SetTilesLocked(gridUid, true);
        }
    }

    // Every elimination in a tick is judged together, after all of them.
    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<KsDeathmatchComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            DeleteStrandedClones(component);

            if (component.Phase != KsDeathmatchPhase.Running)
                continue;

            if (component.EndCheckPending)
            {
                component.EndCheckPending = false;
                CheckWinner((uid, component));
            }
            else if (_gameTiming.CurTime >= component.EndsAt)
            {
                EndMatch((uid, component), KsPopupMessage.Create(ResultTimeUp));
            }
        }
    }

    [SubscribeLocalEvent]
    private void OnEndRequested(Entity<KsDeathmatchComponent> entity, ref KsMinigameEndRequestedEvent args)
    {
        if (entity.Comp.Phase == KsDeathmatchPhase.Running)
            EndMatch(entity, KsPopupMessage.Create(ResultDraw));
    }

    private void CheckWinner(Entity<KsDeathmatchComponent> entity)
    {
        var alive = entity.Comp.Players.FindAll(entry => !entry.Eliminated);
        if (alive.Count > 1)
            return;

        var result = alive.Count == 1
            ? KsPopupMessage.Create(ResultWinner, ("name", alive[0].Name))
            : KsPopupMessage.Create(ResultDraw);
        EndMatch(entity, result, alive.Count == 1 ? alive[0] : null);
    }

    private void EndMatch(Entity<KsDeathmatchComponent> entity, KsPopupMessage result, KsDeathmatchEntry? winner = null)
    {
        entity.Comp.Phase = KsDeathmatchPhase.Over;
        var lobbyComp = Comp<KsMinigameLobbyComponent>(entity);
        var lobby = (entity.Owner, lobbyComp);
        _lobbies.SetStatus(lobby, null);
        _lobbies.EndGame(lobby, result);

        // Through the end delay nothing falls on the winner or teleports them away from their confetti.
        _modifiers.StopHazards(lobby, entity.Comp.Arena, entity.Comp.Players.Select(entry => entry.Clone));
        ProtectSurvivors(entity.Comp);
        Announce(entity.Comp, result);
        SendFade(entity.Comp.Arena, lobbyComp.CloseAt);

        var players = ParticipantFilter(entity.Comp);
        if (winner != null)
        {
            _celebration.Celebrate(winner.Clone, players);
            if (_playerManager.TryGetSessionById(winner.User, out var winnerSession))
                _celebration.ShowWin(winnerSession);
        }

        var ghosts = _notices.GetGhostFilter();
        ghosts.RemovePlayers(players.Recipients);
        _notices.NotifyGhosts(GhostResult(lobbyComp.MatchNumber, entity.Comp.Map, winner), ghosts);
    }

    /// <summary>
    ///     Nothing can kill whoever is still standing once the match is over: a last loser's explosive death, bleeding or a
    ///         bullet still in the air would otherwise take the winner out of their body before the end delay and its fade.
    /// </summary>
    private void ProtectSurvivors(KsDeathmatchComponent component)
    {
        foreach (var entry in component.Players)
        {
            if (!entry.Eliminated && !TerminatingOrDeleted(entry.Clone))
                _godmode.EnableGodmode(entry.Clone);
        }
    }

    /// <summary>The deadchat line about how the match ended: the winner and the map, or "no winner".</summary>
    private KsPopupMessage GhostResult(int matchNumber, ProtoId<KsDeathmatchMapPrototype>? map, KsDeathmatchEntry? winner)
    {
        var mapName = map != null && ProtoMan.TryIndex(map.Value, out var mapPrototype)
            ? KsPopupMessage.Create(mapPrototype.Name)
            : KsPopupMessage.Create(RandomMapName);

        if (winner != null)
            return KsPopupMessage.Create(NoticeWinner,
                ("name", FormattedMessage.EscapeText(winner.Name)), ("id", matchNumber), ("map", mapName));

        return KsPopupMessage.Create(NoticeNoWinner, ("id", matchNumber), ("map", mapName));
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        var query = EntityQueryEnumerator<KsDeathmatchComponent>();
        while (query.MoveNext(out _, out var component))
        {
            Forget(component);
        }
    }
}
