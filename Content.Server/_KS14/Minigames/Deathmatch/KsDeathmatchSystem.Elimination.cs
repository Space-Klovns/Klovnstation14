using System.Linq;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames.Deathmatch;

// Dropping a player out of a match, and telling the others.
public sealed partial class KsDeathmatchSystem
{
    /// <summary>How long the end-of-match fade to black takes.</summary>
    private static readonly TimeSpan FadeDuration = TimeSpan.FromSeconds(1);

    private static readonly LocId EliminatedAnnouncement = "ks-deathmatch-eliminated";
    private static readonly LocId StatusAlive = "ks-deathmatch-status-alive";

    /// <summary>
    ///     Takes a player out of the match: their mind goes back to their ghost and the clone is left as a corpse, or
    ///         deleted if it is still alive. Does nothing for a player already out, so every cause may call it.
    /// </summary>
    public void Eliminate(Entity<KsDeathmatchComponent> lobby, NetUserId user, KsTemporaryBodyReleaseReason reason)
    {
        if (lobby.Comp.Players.Find(candidate => candidate.User == user) is not { Eliminated: false } entry)
            return;

        // Marked first: releasing the body raises an event that comes back here.
        entry.Eliminated = true;

        var clone = entry.Clone;
        var cloneGone = TerminatingOrDeleted(clone);
        var cloneDead = !cloneGone && _mobStateSystem.IsDead(clone);
        _bodies.Release(clone, reason, deleteBody: false);

        // A body that is not a corpse must not be left standing in the arena. Judged on the next tick: whatever took
        // the player out (an admin's control-mob) may be about to take the body, and then it is theirs.
        entry.CloneDeletePending = !cloneGone && !cloneDead;

        if (lobby.Comp.Phase != KsDeathmatchPhase.Running)
            return;

        lobby.Comp.EndCheckPending = true;
        Announce(lobby.Comp, KsPopupMessage.Create(EliminatedAnnouncement, ("name", entry.Name), ("remaining", CountRemaining(lobby.Comp))));
        UpdateStatus(lobby);
    }

    private void UpdateStatus(Entity<KsDeathmatchComponent> lobby)
    {
        _lobbies.SetStatus((lobby.Owner, Comp<KsMinigameLobbyComponent>(lobby)),
            KsPopupMessage.Create(StatusAlive, ("remaining", CountRemaining(lobby.Comp))));
    }

    private static int CountRemaining(KsDeathmatchComponent component)
    {
        return component.Players.Count(candidate => !candidate.Eliminated);
    }

    /// <summary>Deletes the living clones of eliminated players that nobody has taken over since.</summary>
    private void DeleteStrandedClones(KsDeathmatchComponent component)
    {
        foreach (var entry in component.Players)
        {
            if (!entry.CloneDeletePending)
                continue;

            entry.CloneDeletePending = false;
            if (!TerminatingOrDeleted(entry.Clone) && !_mindSystem.TryGetMind(entry.Clone, out _, out _))
                QueueDel(entry.Clone);
        }
    }

    /// <summary>Prints a chat line to everyone who entered the match, wherever they are now.</summary>
    private void Announce(KsDeathmatchComponent component, KsPopupMessage message)
    {
        _notices.SendChatLine(ParticipantFilter(component), message);
    }

    /// <summary>
    ///     Tells everyone on the arena map to fade to black so that they are fully black the moment the lobby closes
    ///         at <paramref name="closeAt"/>, which is when the arena is torn down.
    /// </summary>
    private void SendFade(EntityUid? arena, TimeSpan? closeAt)
    {
        if (arena is not { } map || closeAt is not { } end || !TryComp<MapComponent>(map, out var mapComponent))
            return;

        RaiseNetworkEvent(new KsDeathmatchFadeEvent(end - FadeDuration, FadeDuration), Filter.BroadcastMap(mapComponent.MapId));
    }

    /// <summary>Every player who entered the match, as a filter for a line or a sound.</summary>
    private Filter ParticipantFilter(KsDeathmatchComponent component)
    {
        var filter = Filter.Empty();
        foreach (var entry in component.Players)
        {
            if (_playerManager.TryGetSessionById(entry.User, out var session))
                filter.AddPlayer(session);
        }

        return filter;
    }
}
