using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

/// <summary>
///     If added to a gun, then this gun can only be fired while it is the selected gun of a
///         <see cref="GunSwitchingComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(GunSwitchingSystem))]
public sealed partial class GunSwitchingTargetGunComponent : Component;