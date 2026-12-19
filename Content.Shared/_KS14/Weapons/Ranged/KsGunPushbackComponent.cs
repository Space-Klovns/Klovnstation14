namespace Content.Shared._KS14.Weapons.Ranged;

/// <summary>
///     Pushes whoever fires this gun back with each shot as a spray does: themselves while they float, in place of the
///         recoil every gun has, or the grid they stand on while gravity holds them down. For tools that fire through a
///         gun but should still push like the spray they replaced, like the fire extinguisher.
/// </summary>
[RegisterComponent]
public sealed partial class KsGunPushbackComponent : Component
{
    /// <summary>
    ///     The impulse each shot gives a shooter who floats.
    /// </summary>
    [DataField]
    public float UserImpulse = 40f;

    /// <summary>
    ///     The impulse each shot gives the grid its shooter stands on, before <c>shuttle.grid_impulse_multiplier</c>, which
    ///         makes up for how light grids are. Zero leaves grids alone.
    /// </summary>
    [DataField]
    public float GridImpulse = 40f;
}
