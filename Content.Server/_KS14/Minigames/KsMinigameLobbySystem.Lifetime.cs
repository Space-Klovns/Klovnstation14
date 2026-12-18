using Content.Shared._KS14.Minigames;
using Content.Shared.Ghost;
using Content.Shared.GameTicking;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames;

// What ends or changes a lobby without a member asking: disconnects, losing the ghost body, the round restarting, timers.
public sealed partial class KsMinigameLobbySystem
{
    private readonly List<(Entity<KsMinigameLobbyComponent> Lobby, KsMinigameCloseReason Reason)> _due = new();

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
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsMinigameLobbyComponent>();
        while (query.MoveNext(out var uid, out var lobby))
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (lobby.Phase == KsMinigamePhase.Gathering && now >= lobby.IdleCloseAt)
                _due.Add(((uid, lobby), KsMinigameCloseReason.Idle));
            else if (lobby.Phase == KsMinigamePhase.Ending && lobby.CloseAt is { } closeAt && now >= closeAt)
                _due.Add(((uid, lobby), KsMinigameCloseReason.Ended));
        }

        // Closing lets the type delete things, so it happens after the enumeration.
        foreach (var (lobby, reason) in _due)
        {
            Close(lobby, reason);
        }

        _due.Clear();
    }
}
