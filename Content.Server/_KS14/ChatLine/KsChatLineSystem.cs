using Content.Shared._KS14.ChatLine;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Player;

namespace Content.Server._KS14.ChatLine;

/// <summary>
///     Prints lines in players' chats, each in their own language.
/// </summary>
public sealed partial class KsChatLineSystem : EntitySystem
{
    /// <summary>Prints a line in the chat of each given player, in a colour of its own if one is given.</summary>
    public void Send(Filter recipients, KsPopupMessage message, Color? color = null)
        => RaiseNetworkEvent(new KsChatLineEvent(message.ToPayload(EntityManager), color), recipients);
}
