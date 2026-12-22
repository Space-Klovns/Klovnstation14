namespace Content.Server._KS14.NPC.Melee;

/// <summary>
/// An NPC with strong natural attacks, which only takes up a melee weapon that beats them.
/// </summary>
[RegisterComponent, Access(typeof(KsNpcMeleeWeaponSystem))]
public sealed partial class KsNpcPickyMeleeComponent : Component
{
    /// <summary>A melee weapon must deal more than this, switched on and wielded, to be worth holding.</summary>
    [DataField]
    public float MinimumDamage = 15f;
}
