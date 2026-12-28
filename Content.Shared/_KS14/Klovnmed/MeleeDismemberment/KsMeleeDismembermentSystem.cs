using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared._KS14.Klovnmed.DismembermentByDamage;
using Content.Shared._KS14.Klovnmed.ItemLimb;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Body;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.IdentityManagement;
using Content.Shared.Kitchen.Components;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Klovnmed.MeleeDismemberment;

/// <summary>
///     Hacking a chosen body part off someone with a sharp weapon. Each repeat of the do-after is an ordinary melee
///         attack, and what it deals to the body is also done to the part, which comes off once it has taken enough.
/// </summary>
/// <remarks>
///     How much is enough falls with the body's damage, on a curve of its own
///         (<see cref="DismembermentByDamageSystem.GetThresholdMultiplier"/>). The part's own damage is ordinary damage, so
///         any it already had counts. Nothing else that hurts a body hurts its parts: that is a balance decision.
/// </remarks>
public sealed partial class KsMeleeDismembermentSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private BodyHierarchySystem _bodyHierarchySystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private DismembermentByDamageSystem _dismembermentByDamageSystem = default!;
    [Dependency] private DismembermentSystem _dismembermentSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedMeleeWeaponSystem _meleeWeaponSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    [Dependency] private EntityQuery<DoAfterComponent> _doAfterQuery = default!;
    [Dependency] private EntityQuery<KsMeleeDismemberableComponent> _dismemberableQuery = default!;
    [Dependency] private EntityQuery<KsItemLimbComponent> _itemLimbQuery = default!;
    [Dependency] private EntityQuery<MeleeWeaponComponent> _meleeWeaponQuery = default!;

    private const float PartThrowSpeed = 5f;

    [SubscribeLocalEvent]
    private void OnGetVerbs(Entity<SharpComponent> entity, ref GetVerbsEvent<UtilityVerb> args)
    {
        if (args.Hands == null || args.Using != entity.Owner || !args.CanAccess || !args.CanInteract)
            return;

        var userUid = args.User;
        if (!_dismemberableQuery.TryComp(args.Target, out var dismemberableComponent))
            return;

        var victimEntity = new Entity<KsMeleeDismemberableComponent>(args.Target, dismemberableComponent);
        if (!CanSwingAt(userUid, victimEntity, entity.Owner))
            return;

        foreach (var (category, part) in dismemberableComponent.Parts)
        {
            if (!_bodyHierarchySystem.TryGetOrgan(victimEntity.Owner, category, out _))
                continue;

            var allowed = IsAllowed(victimEntity, part);
            args.Verbs.Add(new UtilityVerb
            {
                Category = VerbCategory.KsDismember,
                KsCategoryIconEntity = GetNetEntity(entity.Owner),
                TextStyleClass = Verb.DefaultTextStyleClass,
                Text = Loc.GetString("ks-dismember-verb-text", ("part", Loc.GetString(part.Name, ("case", "nominative")))),
                Message = Loc.GetString(allowed ? "ks-dismember-verb-message" : "ks-dismember-verb-message-incapacitated"),
                Disabled = !allowed,
                Impact = LogImpact.High,
                Act = () => TryStartDismembering(userUid, victimEntity.AsNullable(), entity.Owner, category),
            });
        }
    }

    /// <summary>
    ///     Starts hacking at a part of someone, which goes on until it comes off or is interrupted.
    /// </summary>
    /// <returns>Whether it started.</returns>
    public bool TryStartDismembering(EntityUid userUid, Entity<KsMeleeDismemberableComponent?> victimEntity, EntityUid weaponUid, ProtoId<OrganCategoryPrototype> category)
    {
        if (!_dismemberableQuery.Resolve(victimEntity.Owner, ref victimEntity.Comp, logMissing: false) ||
            !CanDismember(userUid, (victimEntity.Owner, victimEntity.Comp), weaponUid, category, out var part, out _))
            return false;

        var attackRate = _meleeWeaponSystem.GetAttackRate(weaponUid, userUid);
        if (attackRate <= 0f)
            return false;

        CancelOtherParts(userUid, category);

        var doAfterArgs = new DoAfterArgs(EntityManager, userUid, victimEntity.Comp.SwingDelay / attackRate, new KsMeleeDismemberDoAfterEvent(category), weaponUid, target: victimEntity.Owner, used: weaponUid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        if (!_doAfterSystem.TryStartDoAfter(doAfterArgs))
            return false;

        PopupAbout("ks-dismember-start", userUid, victimEntity.Owner, part);
        return true;
    }

    /// <summary>
    ///     Stops the user hacking at any other part, so that picking a new one switches to it. The do-afters count as
    ///         duplicates whatever the part, so otherwise the new one would only stop the old. Picking the same part again
    ///         is left to do that.
    /// </summary>
    private void CancelOtherParts(EntityUid userUid, ProtoId<OrganCategoryPrototype> category)
    {
        if (!_doAfterQuery.TryComp(userUid, out var doAfterComponent))
            return;

        foreach (var doAfter in doAfterComponent.DoAfters.Values)
        {
            if (doAfter.Args.Event is KsMeleeDismemberDoAfterEvent dismemberEvent && dismemberEvent.Category != category)
                _doAfterSystem.Cancel(doAfter.Id, doAfterComponent);
        }
    }

    [SubscribeLocalEvent]
    private void OnDoAfter(Entity<SharpComponent> entity, ref KsMeleeDismemberDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } victimUid)
            return;

        args.Handled = true;

        if (!_dismemberableQuery.TryComp(victimUid, out var dismemberableComponent) ||
            !_meleeWeaponQuery.TryComp(entity.Owner, out var meleeWeaponComponent) ||
            !CanDismember(args.User, (victimUid, dismemberableComponent), entity.Owner, args.Category, out var part, out var organEntity))
            return;

        // Still recovering from an attack made in the meantime, so this swing is skipped rather than ending it all.
        if (meleeWeaponComponent.NextAttack > _gameTiming.CurTime)
        {
            args.Repeat = true;
            return;
        }

        var damageBefore = _damageableSystem.GetAllDamage(victimUid);

        // Not by entering combat mode for the swing: that closes the user's open menus, every time.
        if (!_meleeWeaponSystem.AttemptLightAttack(args.User, entity.Owner, meleeWeaponComponent, victimUid, ksRequireCombatMode: false))
            return;

        // The attack can have destroyed the victim, or taken the part off by itself.
        if (TerminatingOrDeleted(victimUid) ||
            !_bodyHierarchySystem.TryGetOrgan(victimUid, args.Category, out var organAfterEntity) ||
            organAfterEntity.Value.Owner != organEntity.Value.Owner)
            return;

        // What got through to the body, so its resistances aren't applied again.
        var organUid = organEntity.Value.Owner;
        var damageDealt = DamageSpecifier.GetPositive(_damageableSystem.GetAllDamage(victimUid) - damageBefore);
        _damageableSystem.ChangeDamage(organUid, damageDealt, ignoreResistances: true, interruptsDoAfters: false, origin: args.User, ignoreGlobalModifiers: true);

        var organDamage = _dismembermentByDamageSystem.SumWeakeningDamage(victimUid, _damageableSystem.GetAllDamage(organUid));

        if (organDamage < part.Threshold * _dismembermentByDamageSystem.GetThresholdMultiplier(victimUid))
        {
            args.Repeat = true;
            return;
        }

        PopupAbout("ks-dismember-finish", args.User, victimUid, part);

        // Or it would come off again at a touch, once reattached. Not an item, which this would repair.
        if (!_itemLimbQuery.HasComp(organUid))
            _damageableSystem.ClearAllDamage(organUid);

        _dismembermentSystem.DismemberPart(victimUid, organUid, throwSpeed: PartThrowSpeed, cause: args.User);
    }

    private bool CanDismember(
        EntityUid userUid,
        Entity<KsMeleeDismemberableComponent> victimEntity,
        EntityUid weaponUid,
        ProtoId<OrganCategoryPrototype> category,
        [NotNullWhen(true)] out KsMeleeDismemberablePart? part,
        [NotNullWhen(true)] out Entity<OrganComponent>? organEntity)
    {
        organEntity = null;
        return victimEntity.Comp.Parts.TryGetValue(category, out part) &&
            _bodyHierarchySystem.TryGetOrgan(victimEntity.Owner, category, out organEntity) &&
            CanSwingAt(userUid, victimEntity, weaponUid) &&
            IsAllowed(victimEntity, part);
    }

    /// <returns>Whether the weapon is good enough, and may be used on the victim.</returns>
    private bool CanSwingAt(EntityUid userUid, Entity<KsMeleeDismemberableComponent> victimEntity, EntityUid weaponUid)
    {
        if (!_meleeWeaponQuery.TryComp(weaponUid, out var meleeWeaponComponent) ||
            !HasComp<CombatModeComponent>(userUid))
            return false;

        // The attack itself would only refuse at the end of the swing.
        if (HasComp<MeleeRequiresWieldComponent>(weaponUid) && TryComp<WieldableComponent>(weaponUid, out var wieldableComponent) && !wieldableComponent.Wielded)
            return false;

        var weaponDamage = _dismembermentByDamageSystem.SumWeakeningDamage(
            victimEntity.Owner,
            _meleeWeaponSystem.GetDamage(weaponUid, userUid, meleeWeaponComponent));

        return weaponDamage >= victimEntity.Comp.MinimumWeaponDamage &&
            _actionBlockerSystem.CanAttack(userUid, victimEntity.Owner, (weaponUid, meleeWeaponComponent), pure: true);
    }

    private bool IsAllowed(EntityUid victimUid, KsMeleeDismemberablePart part)
    {
        return !part.RequiresIncapacitated || !_actionBlockerSystem.CanInteract(victimUid, null);
    }

    private void PopupAbout(string messageId, EntityUid userUid, EntityUid victimUid, KsMeleeDismemberablePart part)
    {
        _popupSystem.PopupEntity(
            KsPopupMessage.Create(
                userUid == victimUid ? messageId + "-self" : messageId,
                ("user", Identity.Entity(userUid, EntityManager)),
                ("victim", Identity.Entity(victimUid, EntityManager)),
                ("part", KsPopupMessage.Create(part.Name, ("case", "accusative")))),
            victimUid,
            type: PopupType.LargeCaution);
    }
}
