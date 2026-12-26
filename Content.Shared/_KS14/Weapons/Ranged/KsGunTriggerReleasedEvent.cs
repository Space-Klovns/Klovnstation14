using Robust.Shared.Player;

namespace Content.Shared._KS14.Weapons.Ranged;

/// <summary>
///     Raised on a gun when the player firing it lets go of the trigger, after its shot counter is reset. Predicted.
///         Not raised for a gun nobody holds a button for, such as an NPC's.
/// </summary>
/// <param name="PlayerUid">The player's own body, also when something else (a mech) is what fires the gun.</param>
[ByRefEvent]
public readonly record struct KsGunTriggerReleasedEvent(EntityUid PlayerUid, ICommonSession Session);
