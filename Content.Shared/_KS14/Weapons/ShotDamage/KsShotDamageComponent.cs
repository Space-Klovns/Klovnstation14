using Content.Shared.Damage;

namespace Content.Shared._KS14.Weapons.ShotDamage;

/// <summary>
///     What a projectile deals without what its current shot changed about it. Only on one whose shot did.
/// </summary>
[RegisterComponent, Access(typeof(KsShotDamageSystem))]
public sealed partial class KsShotDamageComponent : Component
{
    [DataField]
    public DamageSpecifier UnmodifiedDamage = new();
}
