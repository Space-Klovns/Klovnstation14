using Robust.Shared.Map;

namespace Content.Shared.Projectiles;

// A reflection makes its reflector the Weapon, and what the gun adds to its shots still goes for this one.
public sealed partial class ProjectileComponent
{
    /// <summary>
    ///     What last reflected this, and was made its <see cref="Weapon"/> by that.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? KsReflector;

    /// <summary>
    ///     The gun that fired this before <see cref="KsReflector"/> reflected it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? KsReflectedGun;

    /// <summary>
    ///     Where <see cref="KsReflector"/> turned this round. Each side's own, as its copy got there by itself.
    /// </summary>
    [ViewVariables]
    public MapCoordinates? KsReflectedAt;

    /// <summary>
    ///     The gun that fired this, however often it has been reflected. One that is picked up and fired again has a new
    ///         <see cref="Weapon"/>, so what reflected it before no longer counts.
    /// </summary>
    [ViewVariables]
    public EntityUid? KsGun => KsReflector != null && KsReflector == Weapon ? KsReflectedGun : Weapon;
}
