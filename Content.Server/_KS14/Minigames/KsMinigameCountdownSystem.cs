using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Minigames;

/// <summary>
///     The ready rules of a gathering lobby: whether it can start, and when its countdown runs, is cut short and is
///         cancelled. <see cref="KsMinigameLobbySystem"/> says when something changed, tells the players, and starts the
///         game once <see cref="KsMinigameLobbyComponent.StartAt"/> is reached.
/// </summary>
public sealed partial class KsMinigameCountdownSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsMinigameOptionsSystem _options = default!;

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

    /// <summary>
    ///     Recomputes the countdown from the members and their readiness. A countdown can only run while the lobby can
    ///         start; otherwise it is cancelled. Integer percent maths only, so a half of a lobby is exact.
    /// </summary>
    public void Refresh(Entity<KsMinigameLobbyComponent> lobby)
    {
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return;

        if (CanStart(lobby) != null)
        {
            Cancel(lobby);
            return;
        }

        var prototype = ProtoMan.Index(lobby.Comp.Minigame);
        var members = lobby.Comp.Members.Count;
        var ready = lobby.Comp.Ready.Count;
        if (!lobby.Comp.StartForced && ready * 100 < members * prototype.ReadyPercent)
        {
            Cancel(lobby);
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
    public void Cancel(Entity<KsMinigameLobbyComponent> lobby)
    {
        lobby.Comp.StartForced = false;
        if (lobby.Comp.StartAt == null)
            return;

        lobby.Comp.StartAt = null;
        lobby.Comp.IdleCloseAt = _gameTiming.CurTime + ProtoMan.Index(lobby.Comp.Minigame).IdleTimeout;
    }

    /// <summary>
    ///     Re-evaluates a lobby that has ready members but no countdown. Something a lobby action does not see (a
    ///         member becoming a ghost again) can make it startable.
    /// </summary>
    /// <returns>Whether a countdown now runs that didn't.</returns>
    public bool TryRearm(Entity<KsMinigameLobbyComponent> lobby)
    {
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering || lobby.Comp.StartAt != null || lobby.Comp.Ready.Count == 0)
            return false;

        Refresh(lobby);
        return lobby.Comp.StartAt != null;
    }

    /// <summary>
    ///     Runs the short countdown whatever the readiness, for as long as the lobby can start.
    /// </summary>
    /// <returns>False if it was already forced.</returns>
    public bool Force(Entity<KsMinigameLobbyComponent> lobby)
    {
        if (lobby.Comp.StartForced)
            return false;

        lobby.Comp.StartForced = true;
        Hurry(lobby, ProtoMan.Index(lobby.Comp.Minigame));
        return true;
    }

    /// <summary>Cuts the countdown to the short one, never lengthening a shorter countdown.</summary>
    private void Hurry(Entity<KsMinigameLobbyComponent> lobby, KsMinigamePrototype prototype)
    {
        var soon = _gameTiming.CurTime + prototype.ShortStartCountdown;
        lobby.Comp.StartAt = lobby.Comp.StartAt is { } at && at < soon ? at : soon;
    }
}
