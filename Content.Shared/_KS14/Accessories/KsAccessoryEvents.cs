namespace Content.Shared._KS14.Accessories;

/// <summary>
///     Asks whether an accessory may be attached. Pure: handlers only set <see cref="Cancelled"/> and
///         <see cref="Reason"/>. Raised on both the holder and the accessory.
/// </summary>
[ByRefEvent]
public record struct KsCanAttachAccessoryEvent(EntityUid Holder, EntityUid Accessory, bool Cancelled = false, LocId? Reason = null);
