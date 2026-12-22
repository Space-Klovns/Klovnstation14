using Content.Shared._KS14.Minigames;

namespace Content.Server._KS14.Minigames;

// The ready rules: when the countdown runs, is cut short and is cancelled.
public sealed partial class KsMinigameLobbySystem
{
    /// <summary>
    ///     Recomputes the countdown from the members and their readiness. A countdown can only run while the lobby can
    ///         start; otherwise it is cancelled. Integer percent maths only, so a half of a lobby is exact.
    /// </summary>
    private void UpdateCountdown(Entity<KsMinigameLobbyComponent> lobby)
    {
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return;

        if (CanStart(lobby) != null)
        {
            CancelCountdown(lobby);
            return;
        }

        var prototype = ProtoMan.Index(lobby.Comp.Minigame);
        var members = lobby.Comp.Members.Count;
        var ready = lobby.Comp.Ready.Count;
        if (!lobby.Comp.StartForced && ready * 100 < members * prototype.ReadyPercent)
        {
            CancelCountdown(lobby);
            return;
        }

        if (lobby.Comp.StartAt == null)
            lobby.Comp.StartAt = _gameTiming.CurTime + prototype.StartCountdown;

        if (ready * 100 >= members * prototype.HurryPercent)
            Hurry(lobby, prototype);
    }

    /// <summary>
    ///     Stops the countdown, forced or not. The members were busy readying, so the lobby is not idle: the idle timer
    ///         starts over.
    /// </summary>
    private void CancelCountdown(Entity<KsMinigameLobbyComponent> lobby)
    {
        lobby.Comp.StartForced = false;
        if (lobby.Comp.StartAt == null)
            return;

        lobby.Comp.StartAt = null;
        lobby.Comp.IdleCloseAt = _gameTiming.CurTime + ProtoMan.Index(lobby.Comp.Minigame).IdleTimeout;
    }

    /// <summary>
    ///     Re-evaluates the lobbies that have ready members but no countdown. Something a lobby action does not see (a
    ///         member becoming a ghost again) can make them startable.
    /// </summary>
    private void RearmCountdown(Entity<KsMinigameLobbyComponent> lobby)
    {
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering || lobby.Comp.StartAt != null || lobby.Comp.Ready.Count == 0)
            return;

        UpdateCountdown(lobby);
        if (lobby.Comp.StartAt != null)
            Changed();
    }

    /// <summary>Cuts the countdown to the short one, never lengthening a shorter countdown.</summary>
    private void Hurry(Entity<KsMinigameLobbyComponent> lobby, KsMinigamePrototype prototype)
    {
        var soon = _gameTiming.CurTime + prototype.ShortStartCountdown;
        lobby.Comp.StartAt = lobby.Comp.StartAt is { } at && at < soon ? at : soon;
    }
}
