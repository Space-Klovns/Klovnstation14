using System.Linq;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Network;

namespace Content.Server._KS14.Minigames.Deathmatch;

// Dropping a player out of a match, and telling the others.
public sealed partial class KsDeathmatchSystem
{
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

        // A body that is not a corpse must not be left standing in the arena.
        if (!cloneGone && !cloneDead)
            QueueDel(clone);

        if (lobby.Comp.Phase != KsDeathmatchPhase.Running)
            return;

        lobby.Comp.EndCheckPending = true;
        var remaining = lobby.Comp.Players.Count(candidate => !candidate.Eliminated);
        Announce(lobby.Comp, KsPopupMessage.Create("ks-deathmatch-eliminated", ("name", entry.Name), ("remaining", remaining)));
        UpdateStatus(lobby);
    }

    private void UpdateStatus(Entity<KsDeathmatchComponent> lobby)
    {
        var remaining = lobby.Comp.Players.Count(candidate => !candidate.Eliminated);
        _lobbies.SetStatus((lobby.Owner, Comp<KsMinigameLobbyComponent>(lobby)),
            KsPopupMessage.Create("ks-deathmatch-status-alive", ("remaining", remaining)));
    }

    /// <summary>Shows a large popup to everyone who entered the match, wherever they are now.</summary>
    private void Announce(KsDeathmatchComponent component, KsPopupMessage message)
    {
        foreach (var entry in component.Players)
        {
            if (_playerManager.TryGetSessionById(entry.User, out var session))
                _popupSystem.PopupCursor(message, session, PopupType.Large);
        }
    }
}
