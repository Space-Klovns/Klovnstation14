namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// Raised on something in the arc of a wide swing: whether the swing can hit it. Cancelled, the swing passes over it, on
/// both sides and before any on-hit effect, and still hits the rest. Pure: handlers only cancel.
/// </summary>
/// <param name="User">Who is swinging.</param>
[ByRefEvent]
public record struct KsCanWideSwingHitEvent(EntityUid User, bool Cancelled = false);
