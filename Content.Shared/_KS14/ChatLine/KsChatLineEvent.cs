using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.ChatLine;

/// <summary>
///     Server to client: a line about what the player is taking part in, for their chat, formatted in the client's culture.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsChatLineEvent(KsPopupPayload message) : EntityEventArgs
{
    public readonly KsPopupPayload Message = message;
}
