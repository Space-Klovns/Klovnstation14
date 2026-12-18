using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.Avaria;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Avaria;

public sealed partial class KsAvariaTraitorBriefingSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;
    [ViewVariables] public string LastMessage { get; private set; } = string.Empty;
    [ViewVariables] public int ReceivedCount { get; private set; }

    [SubscribeNetworkEvent]
    private void OnBriefing(KsAvariaTraitorBriefingEvent args)
    {
        var method = args.Code != null ? "pda" : args.Implant ? "implant" : "none";
        var message = Loc.GetString("ks-avaria-traitor-briefing", ("method", method), ("code", args.Code ?? string.Empty));
        LastMessage = message;
        ReceivedCount++;
        var wrapped = Loc.GetString("chat-manager-server-wrap-message", ("message", FormattedMessage.EscapeText(message)));
        _ui.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Server, message, wrapped, NetEntity.Invalid, senderKey: null));
    }
}
