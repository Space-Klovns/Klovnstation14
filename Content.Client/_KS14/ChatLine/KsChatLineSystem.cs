using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.ChatLine;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client._KS14.ChatLine;

/// <summary>
///     Prints a <see cref="KsChatLineEvent"/> in the server channel, with the look of a large popup.
/// </summary>
public sealed partial class KsChatLineSystem : EntitySystem
{
    /// <summary>The colour and weight of a large popup (PopupUIController, PopupType.Large), so the line reads the same.</summary>
    private const string LineColor = "#D3D3D3";
    private const int LineFontSize = 14;

    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;

    /// <summary>Every chat line this client was sent since it connected.</summary>
    [ViewVariables]
    public int LinesReceived { get; private set; }

    /// <summary>The markup of the latest line.</summary>
    [ViewVariables]
    public string LastWrappedMessage { get; private set; } = string.Empty;

    [SubscribeNetworkEvent]
    private void OnChatLine(KsChatLineEvent args)
    {
        if (!args.Message.TryFormat(EntityManager, out var text))
            return;

        LinesReceived++;
        var escaped = FormattedMessage.EscapeText(text);
        LastWrappedMessage = $"[font size={LineFontSize}][bolditalic][color={args.Color?.ToHex() ?? LineColor}]{escaped}[/color][/bolditalic][/font]";
        _userInterfaceManager.GetUIController<ChatUIController>().ProcessChatMessage(
            new ChatMessage(ChatChannel.Server, text, LastWrappedMessage, NetEntity.Invalid, senderKey: null));
    }
}
