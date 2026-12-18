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
            lobby.Comp.StartAt = null;
            lobby.Comp.StartForced = false;
            return;
        }

        var prototype = ProtoMan.Index(lobby.Comp.Minigame);
        var members = lobby.Comp.Members.Count;
        var ready = lobby.Comp.Ready.Count;
        if (!lobby.Comp.StartForced && ready * 100 < members * prototype.ReadyPercent)
        {
            lobby.Comp.StartAt = null;
            return;
        }

        if (lobby.Comp.StartAt == null)
            lobby.Comp.StartAt = _gameTiming.CurTime + prototype.StartCountdown;

        if (ready * 100 >= members * prototype.HurryPercent)
            Hurry(lobby, prototype);
    }

    /// <summary>Cuts the countdown to the short one, never lengthening a shorter countdown.</summary>
    private void Hurry(Entity<KsMinigameLobbyComponent> lobby, KsMinigamePrototype prototype)
    {
        var soon = _gameTiming.CurTime + prototype.ShortStartCountdown;
        lobby.Comp.StartAt = lobby.Comp.StartAt is { } at && at < soon ? at : soon;
    }
}
