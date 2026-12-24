namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

/// <summary>
///     Something a <see cref="GunSwitchingComponent"/> can fire: the gun in one of its slots, or, with both null (the
///         default), the main gun itself.
/// </summary>
public readonly record struct KsGunSwitchOption(string? SlotId, EntityUid? GunUid);
