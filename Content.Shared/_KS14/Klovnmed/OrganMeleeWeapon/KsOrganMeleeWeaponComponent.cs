using Content.Shared.Body;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Klovnmed.OrganMeleeWeapon;

/// <summary>
///     On an organ that is also a melee weapon and gives its body a hand (<see cref="HandOrganComponent"/>), as a
///         chainsaw attached in place of an arm. While attached it is the weapon that hand attacks with, and the hand
///         holds nothing else: it can't be in the hand, being in the body.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(KsOrganMeleeWeaponSystem))]
public sealed partial class KsOrganMeleeWeaponComponent : Component
{
    /// <summary>
    ///     Whether it counts as wielded while attached, if it can be wielded: it is held as firmly as anything can be.
    /// </summary>
    [DataField]
    public bool Wielded = true;
}
