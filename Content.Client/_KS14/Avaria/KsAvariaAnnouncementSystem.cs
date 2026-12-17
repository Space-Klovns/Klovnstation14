using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.Avaria;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Avaria;

public sealed partial class KsAvariaAnnouncementSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;

    [ViewVariables] public string LastMessage { get; private set; } = string.Empty;
    [ViewVariables] public int ReceivedCount { get; private set; }

    [SubscribeNetworkEvent]
    private void OnAnnouncement(KsAvariaAnnouncementEvent args)
    {
        var message = Loc.GetString(args.Message);
        var sender = Loc.GetString("chat-manager-sender-announcement");
        var wrapped = Loc.GetString("chat-manager-sender-announcement-wrap-message",
            ("sender", sender), ("message", FormattedMessage.EscapeText(message)));
        LastMessage = message;
        ReceivedCount++;
        _ui.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Radio, message, wrapped, NetEntity.Invalid, senderKey: null));
    }
}
