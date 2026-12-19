using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.PopupLocalization;

/// <summary>
///     A big popup in the middle of the screen whose letters cycle through the rainbow, for a moment that deserves it.
///         The text is formatted by the recipient, so it follows their language.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsRainbowPopupEvent(KsPopupPayload message, TimeSpan startsAt, TimeSpan lifetime) : EntityEventArgs
{
    public readonly KsPopupPayload Message = message;

    /// <summary>Server time it appears at.</summary>
    public readonly TimeSpan StartsAt = startsAt;

    public readonly TimeSpan Lifetime = lifetime;
}
