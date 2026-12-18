using Robust.Server.Player;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Map;
using System.Linq;
using Content.Server._KS14.Minigames.CharacterCopy;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Server.Mind;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>
///     A deathmatch's match: starting it (arena, clones, minds), judging who is left, ending it and cleaning up.
///         What the lobby offers is in <c>Options</c>, how players drop out in <c>Elimination</c>.
/// </summary>
public sealed partial class KsDeathmatchSystem : EntitySystem
{
    [Dependency] private KsMinigameLobbySystem _lobbies = default!;
    [Dependency] private KsMinigameOptionsSystem _options = default!;
    [Dependency] private KsDeathmatchArenaSystem _arenas = default!;
    [Dependency] private KsCharacterCopySystem _characterCopies = default!;
    [Dependency] private KsTemporaryBodySystem _bodies = default!;
    [Dependency] private MindSystem _mindSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    private static readonly LocId ResultTimeUp = "ks-deathmatch-result-time-up";
    private static readonly LocId ResultWinner = "ks-deathmatch-result-winner";
    private static readonly LocId ResultDraw = "ks-deathmatch-result-draw";

    [SubscribeLocalEvent]
    private void OnStarted(Entity<KsDeathmatchComponent> entity, ref KsMinigameStartedEvent args)
    {
        var lobby = (entity.Owner, Comp<KsMinigameLobbyComponent>(entity));
        var sessions = _lobbies.GetMemberSessions(lobby);

        var map = ResolveMap(lobby, sessions.Count);
        if (map == null || _arenas.Load(map, entity) is not { } arena)
        {
            _lobbies.Close(lobby, KsMinigameCloseReason.StartFailed);
            return;
        }

        entity.Comp.Arena = arena;
        var spawns = _arenas.GetSpawns(arena);
        if (spawns.Count == 0)
        {
            Log.Error($"The deathmatch map {map.ID} has no spawn points");
            _lobbies.Close(lobby, KsMinigameCloseReason.StartFailed);
            return;
        }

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
    }

    /// <summary>The arena to play in: the chosen one, if it fits the players, otherwise one that does.</summary>
    private KsDeathmatchMapPrototype? ResolveMap(Entity<KsMinigameLobbyComponent> lobby, int playerCount)
    {
        var maps = GetMaps(lobby.Comp.Settings);
        if (maps.Count == 1 && maps[0].MaxPlayers >= playerCount)
            return maps[0];

        // The choice was random or cannot hold everyone (a random pick made before the players were counted).
        var all = GetMaps(new Dictionary<string, string>());
        var fitting = all.FindAll(map => map.MaxPlayers >= playerCount);
        if (fitting.Count > 0)
            return _random.Pick(fitting);

        return all.Count == 0 ? null : all.MaxBy(map => map.MaxPlayers);
    }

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
        if (chosen != null && ProtoMan.TryIndex<KsDeathmatchLoadoutPrototype>(chosen, out var loadout) && map.Loadouts.Contains(loadout.ID))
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

        Forget(entity.Comp);
    }

    private static void Forget(KsDeathmatchComponent component)
    {
        component.Phase = KsDeathmatchPhase.Over;
        component.Arena = null;
        component.Players.Clear();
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

    private void CheckWinner(Entity<KsDeathmatchComponent> entity)
    {
        var alive = entity.Comp.Players.FindAll(entry => !entry.Eliminated);
        if (alive.Count > 1)
            return;

        var result = alive.Count == 1
            ? KsPopupMessage.Create(ResultWinner, ("name", alive[0].Name))
            : KsPopupMessage.Create(ResultDraw);
        EndMatch(entity, result);
    }

    private void EndMatch(Entity<KsDeathmatchComponent> entity, KsPopupMessage result)
    {
        entity.Comp.Phase = KsDeathmatchPhase.Over;
        var lobby = (entity.Owner, Comp<KsMinigameLobbyComponent>(entity));
        _lobbies.SetStatus(lobby, null);
        _lobbies.EndGame(lobby, result);
        Announce(entity.Comp, result);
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
