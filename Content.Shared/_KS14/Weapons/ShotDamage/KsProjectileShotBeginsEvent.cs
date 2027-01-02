namespace Content.Shared._KS14.Weapons.ShotDamage;

/// <summary>
///     Raised on each projectile a shot fired, before anything changes what the shot deals. What an earlier shot left on a
///         projectile that is its own ammo (an arrow, a syringe) is taken off here.
/// </summary>
[ByRefEvent]
public readonly record struct KsProjectileShotBeginsEvent;
