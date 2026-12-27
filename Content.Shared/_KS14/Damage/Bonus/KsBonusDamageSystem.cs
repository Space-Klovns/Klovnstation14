using Content.Shared._KS14.Perks.Damage;
using Content.Shared._KS14.Weapons.Hitscan;
using Content.Shared.Damage;
using Content.Shared.Damage.Events;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Whitelist;

namespace Content.Shared._KS14.Damage.Bonus;

/// <summary>
///     Adds the damage of <see cref="KsBonusDamageComponent"/> to the hits of what has it.
/// </summary>
public sealed partial class KsBonusDamageSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private EntityQuery<KsBonusDamageComponent> _bonusDamageQuery = default!;

    /// <summary>
    ///     What a hit from <paramref name="weapon"/> does to a target on top of its own damage, before anything resists it.
    ///         Null if nothing.
    /// </summary>
    public DamageSpecifier? GetBonusDamage(Entity<KsBonusDamageComponent?> weapon, EntityUid targetUid, KsBonusDamageHits hit)
    {
        if (!_bonusDamageQuery.Resolve(ref weapon, logMissing: false))
            return null;

        DamageSpecifier? total = null;
        foreach (var bonus in weapon.Comp!.Bonuses)
        {
            if ((bonus.Hits & hit) == 0 || !_whitelistSystem.CheckBoth(targetUid, bonus.Blacklist, bonus.Whitelist))
                continue;

            total = total == null ? new DamageSpecifier(bonus.Damage) : total + bonus.Damage;
        }

        return total;
    }

    [SubscribeLocalEvent]
    private void OnMeleeHit(Entity<KsBonusDamageComponent> entity, ref MeleeHitEvent args)
    {
        if (!args.IsHit)
            return;

        // Per target rather than through the event's BonusDamage, which every target of a wide swing would get.
        foreach (var hitUid in args.HitEntities)
        {
            if (GetBonusDamage(entity.AsNullable(), hitUid, KsBonusDamageHits.Melee) is { } damage)
                _damageableSystem.TryChangeDamage(hitUid, damage, origin: args.User);
        }
    }

    [SubscribeLocalEvent]
    private void OnThrowHit(Entity<KsBonusDamageComponent> entity, ref ThrowDoHitEvent args)
    {
        if (GetBonusDamage(entity.AsNullable(), args.Target, KsBonusDamageHits.Thrown) is { } damage)
            _damageableSystem.TryChangeDamage(args.Target, damage, origin: args.Component.Thrower);
    }

    // Before the perks, which scale the whole hit.
    [SubscribeLocalEvent(before: [typeof(KsPerkGunSystem)])]
    private void OnProjectileHit(Entity<ProjectileComponent> entity, ref ProjectileHitEvent args)
    {
        if (GetShotBonusDamage(entity.Owner, entity.Comp.Weapon, args.Target) is { } damage)
            args.Damage += damage * _damageableSystem.UniversalProjectileDamageModifier;
    }

    [SubscribeLocalEvent]
    private void OnHitscanModify(Entity<HitscanBasicDamageComponent> entity, ref KsHitscanDamageModifyEvent args)
    {
        if (args.Data.HitEntity is { } targetUid &&
            GetShotBonusDamage(entity.Owner, args.Data.Gun, targetUid) is { } damage)
            args.Damage += damage * _damageableSystem.UniversalHitscanDamageModifier;
    }

    private DamageSpecifier? GetShotBonusDamage(EntityUid shotUid, EntityUid? gunUid, EntityUid targetUid)
    {
        var shotDamage = GetBonusDamage(shotUid, targetUid, KsBonusDamageHits.Shot);
        var gunDamage = gunUid is { } uid && uid != shotUid ? GetBonusDamage(uid, targetUid, KsBonusDamageHits.Shot) : null;

        return shotDamage != null && gunDamage != null ? shotDamage + gunDamage : shotDamage ?? gunDamage;
    }

    [SubscribeLocalEvent]
    private void OnDamageExamine(Entity<KsBonusDamageComponent> entity, ref DamageExamineEvent args)
    {
        foreach (var bonus in entity.Comp.Bonuses)
        {
            // What a hit actually adds, so with the same universal modifiers as TryChangeDamage applies. A copy, as
            //      ApplyUniversalAllModifiers scales what it is given.
            var damage = _damageableSystem.ApplyUniversalAllModifiers(new DamageSpecifier(bonus.Damage));
            if (damage.Empty)
                continue;

            if (!args.Message.IsEmpty)
                args.Message.PushNewline();

            args.Message.AddMarkupOrThrow(Loc.GetString("ks-bonus-damage-examine", ("target", Loc.GetString(bonus.TargetName))));

            foreach (var (damageTypeId, amount) in damage.DamageDict)
            {
                if (amount == FixedPoint2.Zero)
                    continue;

                args.Message.PushNewline();
                args.Message.AddMarkupOrThrow(Loc.GetString("damage-value",
                    ("type", ProtoMan.Index<DamageTypePrototype>(damageTypeId).LocalizedName),
                    ("amount", amount)));
            }
        }
    }
}
