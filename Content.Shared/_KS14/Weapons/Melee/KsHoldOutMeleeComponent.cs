namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// While use is held the weapon is kept out in front of the user, pointed at the cursor, and each light attack hits the
///     first thing along it instead of the entity under the cursor.
/// </summary>
/// <remarks>
/// The weapon is drawn out with its wide swing and lingers for a moment after the last attack, so other players see it
///     out for as long as attacks keep coming.
/// </remarks>
[RegisterComponent]
public sealed partial class KsHoldOutMeleeComponent : Component;
