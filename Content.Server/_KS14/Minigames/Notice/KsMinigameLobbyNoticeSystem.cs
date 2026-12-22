using Content.Server._KS14.ChatLine;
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
///     Tells ghosts, with a sound and a chat line, that a minigame lobby was opened, and answers the line's join and view
///         links. Also prints a minigame's lines to its participants and its end-of-game line to deadchat. Nothing in it is
///         specific to one minigame.
/// </summary>
public sealed partial class KsMinigameLobbyNoticeSystem : EntitySystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private KsChatLineSystem _chatLineSystem = default!;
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

        var ghostFilter = GetGhostFilter();
        if (ghostFilter.Count == 0)
            return;

        _audioSystem.PlayGlobal(NoticeSound, ghostFilter, recordReplay: false);
        RaiseNetworkEvent(new KsMinigameLobbyOpenedEvent(lobby.Comp.Id, hostName, lobby.Comp.Minigame), ghostFilter);
    }

    /// <summary>Every session currently attached to a ghost, for a notice aimed at deadchat.</summary>
    public Filter GetGhostFilter()
    {
        var filter = Filter.Empty();
        foreach (var session in _playerManager.Sessions)
        {
            if (session.AttachedEntity is not { } attachedUid || !_ghostQuery.HasComp(attachedUid))
                continue;

            filter.AddPlayer(session);
        }

        return filter;
    }

    /// <summary>Prints a line in the chat of each given player, in their own language.</summary>
    public void SendChatLine(Filter recipients, KsPopupMessage message)
        => _chatLineSystem.Send(recipients, message);

    /// <summary>Prints a deadchat line to the given ghosts, in each one's own language. No sound.</summary>
    public void NotifyGhosts(KsPopupMessage message, Filter ghosts)
        => RaiseNetworkEvent(new KsMinigameGhostNoticeEvent(message.ToPayload(EntityManager)), ghosts);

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
