using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.Announcements;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Announcements;

/// <summary>
///     Puts the server's announcements in the chat, formatted in this client's language: the header and the line, in
///         the channel and the wrap upstream's announcements use.
/// </summary>
public sealed partial class KsAnnouncementSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;

    private static readonly LocId WrapMessage = "chat-manager-sender-announcement-wrap-message";

    [SubscribeNetworkEvent]
    private void OnAnnouncement(KsAnnouncementEvent args)
    {
        if (!args.Message.TryFormat(EntityManager, out var message))
            return;

        // No sender: a plain line, with no header.
        var wrappedMessage = FormattedMessage.EscapeText(message);
        if (args.Sender is { } senderPayload)
        {
            if (!senderPayload.TryFormat(EntityManager, out var sender))
                return;

            wrappedMessage = Loc.GetString(WrapMessage, ("sender", sender), ("message", wrappedMessage));
        }

        _userInterfaceManager.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Radio, message, wrappedMessage, NetEntity.Invalid, senderKey: null, colorOverride: args.Color),
            speechBubble: false);
    }
}
