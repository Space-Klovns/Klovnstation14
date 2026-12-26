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
///     Prints the deadchat lines a minigame sends this client, in the selected culture: the lobby notice and the
///         end-of-game line. A participant's lines are chat lines (<c>KsChatLineSystem</c>).
/// </summary>
public sealed partial class KsMinigameNoticeSystem : EntitySystem
{
    /// <summary>The colour of a dead-channel line, hsl(271.9, 100%, 87.8%).</summary>
    private const string DeadsayColor = "#E2C1FF";

    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;

    /// <summary>Every notice this client was sent since it connected.</summary>
    [ViewVariables]
    public int ReceivedCount { get; private set; }

    /// <summary>Every deadchat notice this client was sent since it connected.</summary>
    [ViewVariables]
    public int GhostNoticesReceived { get; private set; }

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
        var wrappedMessage = $"{WrapDeadsay(message)} {join} {view}";

        LastWrappedMessage = wrappedMessage;

        _userInterfaceManager.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Dead, FormattedMessage.RemoveMarkupPermissive(message), wrappedMessage, NetEntity.Invalid, senderKey: null));
    }

    [SubscribeNetworkEvent]
    private void OnGhostNotice(KsMinigameGhostNoticeEvent args)
    {
        if (!args.Message.TryFormat(EntityManager, out var text))
            return;

        GhostNoticesReceived++;
        var wrapped = WrapDeadsay(text);
        LastWrappedMessage = wrapped;
        _userInterfaceManager.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Dead, FormattedMessage.RemoveMarkupPermissive(text), wrapped, NetEntity.Invalid, senderKey: null));
    }

    /// <summary>A dead-channel line: the deadsay colour and font size. The body is not escaped, as locale text may carry markup.</summary>
    private static string WrapDeadsay(string body)
        => $"[font size={KsGhostRoleFollowTag.FontSize}][color={DeadsayColor}]{body}[/color][/font]";

    private static string Link(string text, string action, int lobbyId)
    {
        return $"[{KsMinigameNoticeTag.TagName}=\"{FormattedMessage.EscapeText(text)}\" action=\"{action}\" lobby=\"{lobbyId}\"/]";
    }
}
