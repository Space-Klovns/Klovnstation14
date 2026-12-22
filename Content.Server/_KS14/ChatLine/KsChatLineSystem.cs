using Content.Shared._KS14.ChatLine;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Player;

namespace Content.Server._KS14.ChatLine;

/// <summary>
///     Prints lines in players' chats, each in their own language.
/// </summary>
public sealed partial class KsChatLineSystem : EntitySystem
{
    /// <summary>Prints a line in the chat of each given player.</summary>
    public void Send(Filter recipients, KsPopupMessage message)
        => RaiseNetworkEvent(new KsChatLineEvent(message.ToPayload(EntityManager)), recipients);
}
