using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

/// <summary>
///     Added to an entity selected by <see cref="GunSwitchingComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent]
[UnsavedComponent]
[Access(typeof(GunSwitchingSystem))]
public sealed partial class ActiveGunSwitchingTargetComponent : Component;