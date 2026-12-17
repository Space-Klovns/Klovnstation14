using Robust.Shared.Map;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
///     Raised on a melee weapon as it attacks, before the attack lands, for the arc its lunge animation swings across
///         and where it points. Both start as the weapon's own arc and the attack's coordinates.
/// </summary>
/// <param name="Heavy">Whether it is a wide swing.</param>
[ByRefEvent]
public record struct KsGetMeleeLungeArcEvent(EntityUid User, bool Heavy, Angle Angle, MapCoordinates Coordinates);
