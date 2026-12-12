using Content.Shared.Physics;

namespace Content.Shared._KS14.Projectiles;

/// <summary>
///     A projectile that goes through anything light goes through (windows, glass airlocks, grilles), as hitscan lasers
///         do, unless that is what it was aimed at. A laser bolt shot at a window still hits it.
/// </summary>
/// <remarks>
///     The projectile's own mask must still include the layers it should be able to hit when aimed, or it never
///         touches them at all.
/// </remarks>
[RegisterComponent]
public sealed partial class KsPassesTransparentComponent : Component
{
    /// <summary>
    ///     Fixture layers that stop it. A fixture on none of these is passed through unless it was aimed at.
    /// </summary>
    [DataField]
    public CollisionGroup OpaqueLayers = CollisionGroup.Opaque;
}
