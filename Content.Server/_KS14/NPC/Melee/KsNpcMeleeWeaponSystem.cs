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

    [SubscribeLocalEvent]
    private void OnKsGetMeleePickupScore(Entity<KsNpcPickyMeleeComponent> entity, ref KsGetMeleePickupScoreEvent args)
    {
        var weapon = args.Weapon;

        // Scored before pathfinding, so that a weak tool cannot send the NPC into an endless pickup loop.
        args.Score = !HasComp<GunComponent>(weapon) && IsWorthHolding(entity.Owner, weapon)
            ? EffectiveDamage(weapon, entity.Comp) * weapon.Comp.AttackRate / 100f
            : 0f;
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
