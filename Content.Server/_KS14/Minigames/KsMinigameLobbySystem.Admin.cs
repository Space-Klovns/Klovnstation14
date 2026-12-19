using System.Linq;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Server.GameTicking;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames;

// Actions for the admin commands. The command's flag is the permission check, so none of these look at flags.
public sealed partial class KsMinigameLobbySystem
{
    /// <summary>Closes a lobby in any phase; a running game is cleaned up as on any close.</summary>
    public KsPopupMessage? ForceClose(int lobbyId)
    {
        if (!TryGetLobby(lobbyId, out var lobby))
            return KsMinigameRefusals.NoSuchLobby;

        Close(lobby, KsMinigameCloseReason.Admin);
        return null;
    }

    /// <summary>Removes a member in any phase, with the same host hand-over and forfeit as any other removal.</summary>
    public KsPopupMessage? ForceKick(int lobbyId, NetUserId target)
    {
        if (!TryGetLobby(lobbyId, out var lobby))
            return KsMinigameRefusals.NoSuchLobby;
        if (!lobby.Comp.Members.Contains(target))
            return KsMinigameRefusals.BadTarget;

        RemoveMember(lobby, target, KsMinigameLeaveReason.Admin);
        return null;
    }

    /// <summary>The host's forced start, for a lobby the admin does not host: the start checks still apply.</summary>
    public KsPopupMessage? ForceStart(int lobbyId)
    {
        if (!TryGetLobby(lobbyId, out var lobby))
            return KsMinigameRefusals.NoSuchLobby;
        if (lobby.Comp.Phase != KsMinigamePhase.Gathering)
            return KsMinigameRefusals.NotGathering;
        if (CanStart(lobby) is { } cannotStart)
            return cannotStart;

        ForceCountdown(lobby);
        return null;
    }

    /// <summary>Ends a running game now, with no winner.</summary>
    public KsPopupMessage? ForceEnd(int lobbyId)
    {
        if (!TryGetLobby(lobbyId, out var lobby))
            return KsMinigameRefusals.NoSuchLobby;
        if (lobby.Comp.Phase != KsMinigamePhase.InGame)
            return KsMinigameRefusals.NotRunning;

        var ev = new KsMinigameEndRequestedEvent();
        RaiseLocalEvent(lobby, ref ev);
        if (lobby.Comp.Phase == KsMinigamePhase.InGame)
            SetEnded(lobby);
        return null;
    }

    private void SetEnded(Entity<KsMinigameLobbyComponent> lobby)
    {
        SetStatus(lobby, null);
        EndGame(lobby, KsMinigameRefusals.EndedByAdmin);
    }

    /// <summary>Creates a lobby the session hosts, skipping the creation cooldown and both lobby limits.</summary>
    public KsPopupMessage? ForceCreate(ICommonSession session, ProtoId<KsMinigamePrototype> type, out Entity<KsMinigameLobbyComponent> lobby)
    {
        lobby = default;
        if (CanUse(session) is { } refusal)
            return refusal;
        if (_gameTicker.RunLevel != GameRunLevel.InRound)
            return KsMinigameRefusals.NotInRound;
        if (TryGetLobbyOf(session.UserId, out _))
            return KsMinigameRefusals.AlreadyInLobby;
        if (!ProtoMan.TryIndex(type, out var prototype))
            return KsMinigameRefusals.UnknownType;

        lobby = SpawnLobby(session, prototype);
        return null;
    }

    /// <summary>Clears a player's creation cooldowns; returns how many were running.</summary>
    public int ResetCreateCooldowns(NetUserId user)
    {
        var now = _gameTiming.CurTime;
        var cleared = 0;
        foreach (var key in _createAllowedAt.Keys.Where(key => key.User == user).ToList())
        {
            if (_createAllowedAt[key] > now)
                cleared++;
            _createAllowedAt.Remove(key);
        }

        Changed();
        return cleared;
    }
}
