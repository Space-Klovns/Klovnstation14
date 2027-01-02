namespace Content.Shared._KS14.Projectiles;

/// <summary>
///     Raised on a projectile that <paramref name="ReflectorUid"/> has just turned away instead of being hit by it, and which
///         flies on as the reflector's. What was stamped on it for its first shooter's sake no longer holds.
/// </summary>
[ByRefEvent]
public readonly record struct KsProjectileReflectedEvent(EntityUid ReflectorUid);
