using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Melee;

/// <summary>
/// How NPCs with <see cref="KsNpcPickyMeleeComponent"/> judge melee weapons.
/// </summary>
public sealed partial class KsNpcMeleeWeaponSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsNpcPickyMeleeComponent> _pickyQuery = default!;

    /// <summary>The damage types that make something a weapon.</summary>
    private static readonly HashSet<ProtoId<DamageTypePrototype>> AttackDamageTypes =
        ["Blunt", "Slash", "Piercing", "Heat", "Shock", "Cold"];

    /// <summary>
    /// Whether the weapon is good enough for this NPC. Any is, for one that is not picky.
    /// </summary>
    public bool IsWorthHolding(EntityUid uid, Entity<MeleeWeaponComponent> weapon)
        => !_pickyQuery.TryComp(uid, out var pickyComponent) || EffectiveDamage(weapon) > pickyComponent.MinimumDamage;

    /// <summary>
    /// The score of a weapon to a picky NPC, 0 if it is not worth fetching. False for one that is not picky.
    /// </summary>
    public bool TryScorePickup(EntityUid uid, Entity<MeleeWeaponComponent> weapon, out float score)
    {
        score = 0f;
        if (!_pickyQuery.HasComp(uid))
            return false;

        // Scored before pathfinding, so that a weak tool cannot send the NPC into an endless pickup loop.
        if (!HasComp<GunComponent>(weapon) && IsWorthHolding(uid, weapon))
            score = EffectiveDamage(weapon) * weapon.Comp.AttackRate / 100f;

        return true;
    }

    // What it can deal once switched on and wielded; the melee plan does either.
    private float EffectiveDamage(Entity<MeleeWeaponComponent> weapon)
    {
        var damage = AttackDamage(weapon.Comp.Damage);
        if (TryComp<ItemToggleMeleeWeaponComponent>(weapon, out var toggleComponent) &&
            toggleComponent.ActivatedDamage is { } activatedDamage)
            damage = Math.Max(damage, AttackDamage(activatedDamage));

        if (TryComp<IncreaseDamageOnWieldComponent>(weapon, out var wieldComponent))
            damage += AttackDamage(wieldComponent.BonusDamage);

        return damage;
    }

    private static float AttackDamage(DamageSpecifier damage)
    {
        var total = 0f;
        foreach (var (type, value) in damage.DamageDict)
        {
            if (AttackDamageTypes.Contains(type))
                total += (float)value;
        }

        return total;
    }
}
