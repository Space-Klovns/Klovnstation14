using Content.Shared._KS14.Examine;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Damage.Events;
using Robust.Shared.Prototypes;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Whitelist;

namespace Content.Shared._KS14.Bane;

public sealed partial class KsBaneSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;

    [SubscribeLocalEvent]
    private void OnMeleeHit(Entity<KsBaneComponent> entity, ref MeleeHitEvent args)
    {
        if (!args.IsHit)
            return;

        // Per target rather than through BonusDamage, which every target of a wide swing would get.
        foreach (var hitUid in args.HitEntities)
        {
            if (_whitelistSystem.IsWhitelistPass(entity.Comp.Whitelist, hitUid))
                _damageableSystem.TryChangeDamage(hitUid, entity.Comp.Damage, origin: args.User);
        }
    }

    [SubscribeLocalEvent]
    private void OnThrowHit(Entity<KsBaneComponent> entity, ref ThrowDoHitEvent args)
    {
        if (_whitelistSystem.IsWhitelistPass(entity.Comp.Whitelist, args.Target))
            _damageableSystem.TryChangeDamage(args.Target, entity.Comp.Damage, origin: args.Component.Thrower);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsBaneComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using (args.PushKsGroup(nameof(KsBaneComponent), KsExaminePriority.Property))
        {
            args.PushMarkup(Loc.GetString("ks-bane-examine", ("target", Loc.GetString(entity.Comp.TargetName))));
        }
    }

    [SubscribeLocalEvent]
    private void OnDamageExamine(Entity<KsBaneComponent> entity, ref DamageExamineEvent args)
    {
        // What a hit actually adds, so with the same universal modifiers as TryChangeDamage applies.
        // Copy first: ApplyUniversalAllModifiers scales the specifier in place, which must not mutate the component.
        var damage = _damageableSystem.ApplyUniversalAllModifiers(entity.Comp.Damage * 1f);
        if (damage.Empty)
            return;

        if (!args.Message.IsEmpty)
            args.Message.PushNewline();

        args.Message.AddMarkupOrThrow(Loc.GetString("ks-bane-damage-examine", ("target", Loc.GetString(entity.Comp.TargetName))));

        foreach (var (damageTypeId, amount) in damage.DamageDict)
        {
            if (amount == FixedPoint2.Zero)
                continue;

            args.Message.PushNewline();
            args.Message.AddMarkupOrThrow(Loc.GetString("damage-value",
                ("type", _prototypeManager.Index<DamageTypePrototype>(damageTypeId).LocalizedName),
                ("amount", amount)));
        }
    }
}
