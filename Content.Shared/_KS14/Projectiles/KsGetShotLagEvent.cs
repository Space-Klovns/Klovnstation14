namespace Content.Shared._KS14.Projectiles;

/// <summary>
///     Raised on a projectile to ask how far behind the server its shooter saw the world when they fired it: what it meets
///         is judged by how it looked to them, not by what has happened since. Zero for a shot that needs no lag
///         compensation, and on a client. Pure: a handler only raises <see cref="Lag"/>.
/// </summary>
[ByRefEvent]
public record struct KsGetShotLagEvent(TimeSpan Lag);
