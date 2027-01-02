using Content.Shared.Damage.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Melee;

/// <summary>
/// An NPC with strong natural attacks, which only takes up a melee weapon that beats them.
/// </summary>
[RegisterComponent, Access(typeof(KsNpcMeleeWeaponSystem))]
public sealed partial class KsNpcPickyMeleeComponent : Component
{
    /// <summary>
    /// A melee weapon must deal more than this, switched on and wielded, to be worth holding. If unset, what the
    /// NPC's own <c>MeleeWeapon</c> deals.
    /// </summary>
    [DataField]
    public float? MinimumDamage;

    /// <summary>The damage types that make something a weapon.</summary>
    [DataField]
    public HashSet<ProtoId<DamageTypePrototype>> AttackDamageTypes =
        ["Blunt", "Slash", "Piercing", "Heat", "Shock", "Cold"];
}
