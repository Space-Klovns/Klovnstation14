using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.ChatLine;

/// <summary>
///     Server to client: a line about what the player is taking part in, for their chat, formatted in the client's culture.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsChatLineEvent(KsPopupPayload message, Color? color = null) : EntityEventArgs
{
    public readonly KsPopupPayload Message = message;

    /// <summary>The line's colour, or null for the usual one.</summary>
    public readonly Color? Color = color;
}
