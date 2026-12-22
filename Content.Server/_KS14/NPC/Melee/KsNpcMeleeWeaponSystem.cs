using Content.Shared.Damage;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable.Components;

namespace Content.Server._KS14.NPC.Melee;

/// <summary>
/// How NPCs with <see cref="KsNpcPickyMeleeComponent"/> judge melee weapons.
/// </summary>
public sealed partial class KsNpcMeleeWeaponSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsNpcPickyMeleeComponent> _pickyQuery = default!;

    /// <summary>
    /// Whether the weapon is good enough for this NPC. Any is, for one that is not picky.
    /// </summary>
    public bool IsWorthHolding(EntityUid uid, Entity<MeleeWeaponComponent> weapon)
    {
        if (!_pickyQuery.TryComp(uid, out var pickyComponent))
            return true;

        var minimumDamage = pickyComponent.MinimumDamage ??
                            (TryComp<MeleeWeaponComponent>(uid, out var ownComponent)
                                ? AttackDamage(ownComponent.Damage, pickyComponent)
                                : 0f);
        return EffectiveDamage(weapon, pickyComponent) > minimumDamage;
    }

    /// <summary>
    /// The score of a weapon to a picky NPC, 0 if it is not worth fetching. False for one that is not picky.
    /// </summary>
    public bool TryScorePickup(EntityUid uid, Entity<MeleeWeaponComponent> weapon, out float score)
    {
        score = 0f;
        if (!_pickyQuery.TryComp(uid, out var pickyComponent))
            return false;

        // Scored before pathfinding, so that a weak tool cannot send the NPC into an endless pickup loop.
        if (!HasComp<GunComponent>(weapon) && IsWorthHolding(uid, weapon))
            score = EffectiveDamage(weapon, pickyComponent) * weapon.Comp.AttackRate / 100f;

        return true;
    }

    // What it can deal once switched on and wielded; the melee plan does either.
    private float EffectiveDamage(Entity<MeleeWeaponComponent> weapon, KsNpcPickyMeleeComponent pickyComponent)
    {
        var damage = AttackDamage(weapon.Comp.Damage, pickyComponent);
        if (TryComp<ItemToggleMeleeWeaponComponent>(weapon, out var toggleComponent) &&
            toggleComponent.ActivatedDamage is { } activatedDamage)
            damage = Math.Max(damage, AttackDamage(activatedDamage, pickyComponent));

        if (TryComp<IncreaseDamageOnWieldComponent>(weapon, out var wieldComponent))
            damage += AttackDamage(wieldComponent.BonusDamage, pickyComponent);

        return damage;
    }

    private static float AttackDamage(DamageSpecifier damage, KsNpcPickyMeleeComponent pickyComponent)
    {
        var total = 0f;
        foreach (var (type, value) in damage.DamageDict)
        {
            if (pickyComponent.AttackDamageTypes.Contains(type))
                total += (float)value;
        }

        return total;
    }
}
