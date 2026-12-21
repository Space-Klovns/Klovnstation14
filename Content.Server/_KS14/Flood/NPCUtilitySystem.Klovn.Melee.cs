using Content.Shared.Damage;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable.Components;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCUtilitySystem
{
    // The normal gun and melee queries still veto unsuitable targets. Bias
    // their scores before pruning so a shared focus does not bypass gun,
    // range, accessibility or faction checks, nor affect non-Flood NPCs.
    private float KsFloodTargetWeight(NPCBlackboard board, string query, EntityUid target)
    {
        if (query is not ("NearbyMeleeTargets" or "NearbyGunTargets") ||
            !board.TryGetValue<EntityUid>(Content.Server._KS14.Flood.KsFloodSystem.FocusKey, out var focus, EntityManager))
            return 1f;

        return focus == target ? 1f : 0.05f;
    }

    // Score before pathfinding so a weak tool cannot send the NPC into an
    // endless pickup loop. The normal melee plan will wield or activate it.
    private float KsMeleeScore(EntityUid item, MeleeWeaponComponent melee, float threshold)
    {
        if (HasComp<GunComponent>(item))
            return 0f;

        var damage = KsAttackDamage(melee.Damage);
        if (TryComp<ItemToggleMeleeWeaponComponent>(item, out var toggle) && toggle.ActivatedDamage is { } active)
            damage = Math.Max(damage, KsAttackDamage(active));
        if (TryComp<IncreaseDamageOnWieldComponent>(item, out var wield))
            damage += KsAttackDamage(wield.BonusDamage);

        return damage > threshold ? damage * melee.AttackRate / 100f : 0f;
    }

    private static float KsAttackDamage(DamageSpecifier damage)
    {
        var total = 0f;
        foreach (var (type, value) in damage.DamageDict)
        {
            if (type.Id is "Blunt" or "Slash" or "Piercing" or "Heat" or "Shock" or "Cold")
                total += value.Float();
        }

        return total;
    }
}
