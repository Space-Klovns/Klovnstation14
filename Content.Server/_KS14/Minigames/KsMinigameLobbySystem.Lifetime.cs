using Content.Shared._KS14.Minigames;
using Content.Shared.Ghost;
using Content.Server.GameTicking;
using Content.Shared.GameTicking;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames;

// What ends or changes a lobby without a member asking: disconnects, losing the ghost body, the round restarting, timers.
public sealed partial class KsMinigameLobbySystem
{
    private readonly List<(Entity<KsMinigameLobbyComponent> Lobby, KsMinigameCloseReason Reason)> _due = new();
    private readonly List<Entity<KsMinigameLobbyComponent>> _dueStarts = new();

    private static readonly TimeSpan RearmInterval = TimeSpan.FromSeconds(1);
    private TimeSpan _nextRearm;

    public override void Initialize()
    {
        base.Initialize();
        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus == SessionStatus.Disconnected)
            OnSessionDisconnected(args.Session);
    }

    /// <summary>A disconnected player leaves their lobby in every phase; in game the type hears it as a leave.</summary>
    public void OnSessionDisconnected(ICommonSession session)
    {
        if (TryGetLobbyOf(session.UserId, out var lobby))
            RemoveMember(lobby, session.UserId, KsMinigameLeaveReason.Disconnected);
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        // In game, attaching to the clone is the point.
        if (HasComp<GhostComponent>(args.Entity)
            || !TryGetLobbyOf(args.Player.UserId, out var lobby)
            || lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return;

        RemoveMember(lobby, args.Player.UserId, KsMinigameLeaveReason.NotGhost);
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        foreach (var lobby in GetLobbies())
        {
            Close(lobby, KsMinigameCloseReason.RoundRestart);
        }

        _matchesStarted.Clear();
        _createAllowedAt.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var recheck = now >= _nextRearm;
        if (recheck)
        {
            _nextRearm = now + RearmInterval;
            foreach (var (key, allowedAt) in _createAllowedAt)
            {
                if (allowedAt <= now)
                    _createAllowedAt.Remove(key);
            }
        }

        var query = EntityQueryEnumerator<KsMinigameLobbyComponent>();
        while (query.MoveNext(out var uid, out var lobby))
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (recheck)
                RearmCountdown((uid, lobby));

            if (lobby.Phase == KsMinigamePhase.Gathering && lobby.StartAt == null && now >= lobby.IdleCloseAt)
                _due.Add(((uid, lobby), KsMinigameCloseReason.Idle));
            else if (lobby.Phase == KsMinigamePhase.Gathering && lobby.StartAt is { } startAt && now >= startAt)
                _dueStarts.Add((uid, lobby));
            else if (lobby.Phase == KsMinigamePhase.Ending && lobby.CloseAt is { } closeAt && now >= closeAt)
                _due.Add(((uid, lobby), KsMinigameCloseReason.Ended));
        }

        // Closing and starting let the type delete and create things, so they happen after the enumeration.
        foreach (var (lobby, reason) in _due)
        {
            Close(lobby, reason);
        }

        foreach (var lobby in _dueStarts)
        {
            // A countdown that ends while the round is ending would build an arena the restart deletes.
            if (_gameTicker.RunLevel != GameRunLevel.InRound)
                continue;

            if (CanStart(lobby) is { } cannotStart)
            {
                // Something changed under the countdown: cancel it and say why, rather than start anyone unprepared.
                CancelCountdown(lobby);
                TellMembers(lobby, cannotStart);
                Changed();
                continue;
            }

            BeginGame(lobby);
        }

        _due.Clear();
        _dueStarts.Clear();
    }
}
