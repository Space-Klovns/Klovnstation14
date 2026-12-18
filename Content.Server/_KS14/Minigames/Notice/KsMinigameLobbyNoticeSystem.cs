using Content.Shared._KS14.Minigames.Notice;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Ghost;
using Content.Shared.Popups;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames.Notice;

/// <summary>
///     Tells every ghost, with a sound and a chat line, that a minigame lobby was opened, and answers the line's join and
///         view links. Nothing in it is specific to one minigame.
/// </summary>
public sealed partial class KsMinigameLobbyNoticeSystem : EntitySystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private KsMinigameLobbySystem _lobbies = default!;
    [Dependency] private KsMinigamesUiSystem _uiSystem = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;

    private static readonly SoundSpecifier NoticeSound = new SoundPathSpecifier("/Audio/_KS14/GhostSounds/ghost2.ogg");

    [SubscribeLocalEvent]
    private void OnLobbyCreated(ref KsMinigameLobbyCreatedEvent args)
    {
        var lobby = args.Lobby;
        var hostName = _playerManager.TryGetSessionById(lobby.Comp.Host, out var host)
            ? host.Name
            : "?";

        var ghostFilter = Filter.Empty();
        var anyGhost = false;
        foreach (var session in _playerManager.Sessions)
        {
            if (session.AttachedEntity is not { } attachedUid || !_ghostQuery.HasComp(attachedUid))
                continue;

            ghostFilter.AddPlayer(session);
            anyGhost = true;
        }

        if (!anyGhost)
            return;

        _audioSystem.PlayGlobal(NoticeSound, ghostFilter, recordReplay: false);
        RaiseNetworkEvent(new KsMinigameLobbyOpenedEvent(lobby.Comp.Id, hostName, lobby.Comp.Minigame), ghostFilter);
    }

    /// <summary>Join goes through the window's own checks, and the window opens so the player sees the lobby.</summary>
    [SubscribeNetworkEvent]
    private void OnJoinRequest(KsMinigameNoticeJoinRequestEvent args, EntitySessionEventArgs session)
    {
        var sender = session.SenderSession;
        if (_lobbies.Join(sender, args.LobbyId) is { } refusal)
        {
            _popupSystem.PopupCursor(refusal, sender);
            return;
        }

        _uiSystem.OpenEui(sender);
    }

    /// <summary>Opens the window. It does not focus the lobby: the window has no way to.</summary>
    [SubscribeNetworkEvent]
    private void OnViewRequest(KsMinigameNoticeViewRequestEvent args, EntitySessionEventArgs session)
    {
        var sender = session.SenderSession;
        var refusal = _lobbies.CanUse(sender);
        if (refusal == null && !_lobbies.TryGetLobby(args.LobbyId, out _))
            refusal = KsMinigameRefusals.NoSuchLobby;

        if (refusal is { } reason)
        {
            _popupSystem.PopupCursor(reason, sender);
            return;
        }

        _uiSystem.OpenEui(sender);
    }
}
