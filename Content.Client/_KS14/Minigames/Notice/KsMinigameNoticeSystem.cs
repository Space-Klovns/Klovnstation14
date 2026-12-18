using Content.Client._KS14.GhostRoleNotice;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Notice;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Minigames.Notice;

/// <summary>
///     Prints the deadchat line for <see cref="KsMinigameLobbyOpenedEvent"/> in the client's selected culture.
/// </summary>
public sealed partial class KsMinigameNoticeSystem : EntitySystem
{
    /// <summary>The colour of a dead-channel line, hsl(271.9, 100%, 87.8%).</summary>
    private const string DeadsayColor = "#E2C1FF";

    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;

    /// <summary>Every notice this client was sent since it connected.</summary>
    [ViewVariables]
    public int ReceivedCount { get; private set; }

    /// <summary>The markup of the latest notice's chat line.</summary>
    [ViewVariables]
    public string LastWrappedMessage { get; private set; } = string.Empty;

    [SubscribeNetworkEvent]
    private void OnLobbyOpened(KsMinigameLobbyOpenedEvent args)
    {
        ReceivedCount++;

        var minigameName = ProtoMan.TryIndex(args.Minigame, out var minigame) ? Loc.GetString(minigame.Name) : args.Minigame.Id;
        var message = Loc.GetString("ks-minigame-notice-message",
            ("host", FormattedMessage.EscapeText(args.HostName)),
            ("minigame", FormattedMessage.EscapeText(minigameName)));
        var join = Link(Loc.GetString("ks-minigame-notice-join"), KsMinigameNoticeTag.JoinAction, args.LobbyId);
        var view = Link(Loc.GetString("ks-minigame-notice-view"), KsMinigameNoticeTag.ViewAction, args.LobbyId);
        var wrappedMessage = $"[font size={KsGhostRoleFollowTag.FontSize}][color={DeadsayColor}]{message}[/color] {join} {view}[/font]";

        LastWrappedMessage = wrappedMessage;

        _userInterfaceManager.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Dead, FormattedMessage.RemoveMarkupPermissive(message), wrappedMessage, NetEntity.Invalid, senderKey: null));
    }

    private static string Link(string text, string action, int lobbyId)
    {
        return $"[{KsMinigameNoticeTag.TagName}=\"{FormattedMessage.EscapeText(text)}\" action=\"{action}\" lobby=\"{lobbyId}\"/]";
    }
}
