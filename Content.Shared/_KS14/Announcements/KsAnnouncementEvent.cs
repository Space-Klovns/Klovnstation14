using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Announcements;

/// <summary>
///     A station-form announcement (a "<c>Sender</c> Announcement:" header, then the line), sent unformatted: each
///         client formats both in its own language and puts the result in its chat.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAnnouncementEvent(KsPopupPayload? sender, KsPopupPayload message, Color? color) : EntityEventArgs
{
    /// <summary>
    ///     Null: a plain line, with no header and no sender.
    /// </summary>
    public readonly KsPopupPayload? Sender = sender;

    public readonly KsPopupPayload Message = message;

    public readonly Color? Color = color;
}
