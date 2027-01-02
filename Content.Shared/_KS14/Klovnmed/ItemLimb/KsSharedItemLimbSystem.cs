using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Damage.SelfHealing;
using Content.Shared._KS14.InventoryRequiresOrgan;
using Content.Shared._KS14.Klovnmed.OrganAttachmentOperation;
using Content.Shared._KS14.Klovnmed.OrganHeldItem;
using Content.Shared._KS14.Klovnmed.OrganStandsInFor;
using Content.Shared.Body;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.Standing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Whitelist;
using Robust.Shared.Network;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Klovnmed.ItemLimb;

/// <summary>
///     Lets an item that isn't a body part be attached as one (<see cref="KsItemLimbComponent"/>), by the first
///         <see cref="KsItemLimbRulePrototype"/> it matches, in a slot of its body's <see cref="KsItemLimbSlotsComponent"/>.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="OrganAttachmentOperationSystem"/> asks it which categories a used item could go in as
///             (<see cref="KsOrganAttachmentGetCategoryEvent"/>): the body's slots its rule allows, in order, that are
///             missing and whose limb above is there. The server makes the item an organ once the attachment starts, so
///             clients have its components before it goes in, and makes it an item again if it is cancelled or the
///             limb comes off.
///     </para>
///     <para>
///         A slot with a hand makes it a <see cref="KsOrganHeldItemComponent"/>, attacking with, or eating from, the
///             item. One stood on slows its body (<see cref="KsItemLimbBodyComponent"/>), and one that tramples hurts
///             mobs lying underfoot if the item is a weapon. Eaten, the item is deleted, which takes it out of the body
///             like any severed limb.
///     </para>
/// </remarks>
public abstract partial class KsSharedItemLimbSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private BodyHierarchySystem _bodyHierarchySystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private FixtureSystem _fixtureSystem = default!;
    [Dependency] private MovementSpeedModifierSystem _movementSpeedSystem = default!;
    [Dependency] private MeleeSoundSystem _meleeSoundSystem = default!;
    [Dependency] private SharedMeleeWeaponSystem _meleeWeaponSystem = default!;
    [Dependency] private StandingStateSystem _standingSystem = default!;

    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<KsItemLimbComponent> _itemLimbQuery = default!;
    [Dependency] private EntityQuery<KsItemLimbSlotsComponent> _itemLimbSlotsQuery = default!;
    [Dependency] private EntityQuery<KsOrganHeldItemComponent> _organHeldItemQuery = default!;
    [Dependency] private EntityQuery<MeleeWeaponComponent> _meleeWeaponQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<OrganComponent> _organQuery = default!;

    /// <summary>
    ///     The sensor at the feet of a body with a leg that hurts whoever is lying underfoot.
    /// </summary>
    public const string TrampleFixtureId = "ks-item-leg-trample";

    private const float TrampleRadius = 0.35f;

    /// <summary>
    ///     Rules, highest priority first.
    /// </summary>
    private readonly List<KsItemLimbRulePrototype> _rules = new();

    public override void Initialize()
    {
        base.Initialize();

        RebuildRules();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<KsItemLimbRulePrototype>())
            RebuildRules();
    }

    private void RebuildRules()
    {
        _rules.Clear();
        _rules.AddRange(_prototypeManager.EnumeratePrototypes<KsItemLimbRulePrototype>());
        _rules.Sort((a, b) => a.Priority != b.Priority ? b.Priority.CompareTo(a.Priority) : string.CompareOrdinal(a.ID, b.ID));
    }

    /// <summary>
    ///     The first rule <paramref name="itemUid"/> matches, if any. A real organ matches none.
    /// </summary>
    public bool TryGetRule(EntityUid itemUid, [NotNullWhen(true)] out KsItemLimbRulePrototype? rule)
    {
        rule = null;

        if ((_organQuery.HasComp(itemUid) && !_itemLimbQuery.HasComp(itemUid)) ||
            !_itemQuery.TryComp(itemUid, out var itemComponent))
        {
            return false;
        }

        foreach (var candidate in _rules)
        {
            if ((candidate.Sizes != null && !candidate.Sizes.Contains(itemComponent.Size)) ||
                !_whitelistSystem.IsWhitelistPassOrNull(candidate.Whitelist, itemUid))
            {
                continue;
            }

            rule = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     <paramref name="bodyUid"/>'s slot for <paramref name="category"/>, if it has one.
    /// </summary>
    public bool TryGetSlot(EntityUid bodyUid, ProtoId<OrganCategoryPrototype> category, [NotNullWhen(true)] out KsItemLimbSlot? slot)
    {
        slot = null;

        if (!_itemLimbSlotsQuery.TryComp(bodyUid, out var slotsComponent))
            return false;

        foreach (var candidate in slotsComponent.Slots)
        {
            if (candidate.Category != category)
                continue;

            slot = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     The categories <paramref name="itemUid"/> could be attached to <paramref name="target"/> as now, best first:
    ///         slots its rule allows, that <paramref name="categories"/> has, that are missing, and whose limb above is
    ///         there and is flesh, as nothing goes onto the end of an item limb.
    /// </summary>
    public List<ProtoId<OrganCategoryPrototype>> GetAttachableCategories(
        Entity<OrganAttachmentOperationComponent> target,
        HashSet<ProtoId<OrganCategoryPrototype>> categories,
        EntityUid itemUid)
    {
        var result = new List<ProtoId<OrganCategoryPrototype>>();

        if (!TryGetRule(itemUid, out var rule) ||
            !_itemLimbSlotsQuery.TryComp(target, out var slotsComponent))
        {
            return result;
        }

        foreach (var slot in slotsComponent.Slots)
        {
            if (!rule.Kinds.Contains(slot.Kind) ||
                !categories.Contains(slot.Category) ||
                _bodyHierarchySystem.TryGetOrgan(target.Owner, slot.Category, out _))
            {
                continue;
            }

            if (target.Comp.OrganRoutes.TryGetValue(slot.Category, out var routeCategory) &&
                (!_bodyHierarchySystem.TryGetOrgan(target.Owner, routeCategory, out var routeOrgan) ||
                 _itemLimbQuery.HasComp(routeOrgan) ||
                 _organHeldItemQuery.HasComp(routeOrgan)))
            {
                continue;
            }

            result.Add(slot.Category);
        }

        return result;
    }

    [SubscribeLocalEvent]
    private void OnGetAttachmentCategory(Entity<ItemComponent> entity, ref KsOrganAttachmentGetCategoryEvent args)
    {
        args.Found.AddRange(GetAttachableCategories(args.Target, args.Categories, entity));
    }

    [SubscribeLocalEvent]
    private void OnAttachmentStarted(Entity<ItemComponent> entity, ref KsOrganAttachmentStartedEvent args)
    {
        TryMakeLimb(entity, args.Target, args.Category);
    }

    /// <summary>
    ///     Makes <paramref name="itemUid"/> an organ of <paramref name="category"/> for <paramref name="bodyUid"/>, ready to
    ///         go in. Only the server does, before it is inserted, so clients have its components first.
    /// </summary>
    public bool TryMakeLimb(EntityUid itemUid, EntityUid bodyUid, ProtoId<OrganCategoryPrototype> category)
    {
        if (_netManager.IsClient ||
            !TryGetRule(itemUid, out var rule) ||
            !TryGetSlot(bodyUid, category, out var slot) ||
            !rule.Kinds.Contains(slot.Kind))
        {
            return false;
        }

        EnsureComp<OrganComponent>(itemUid);

        var itemLimbComponent = EnsureComp<KsItemLimbComponent>(itemUid);
        itemLimbComponent.Category = category;
        itemLimbComponent.Rule = rule.ID;
        Dirty(itemUid, itemLimbComponent);
        SyncCategory((itemUid, itemLimbComponent));

        if (slot.Hand is { } handId)
        {
            var organHeldItemComponent = EnsureComp<KsOrganHeldItemComponent>(itemUid);
            organHeldItemComponent.HandID = handId;
            organHeldItemComponent.Location = slot.Location;
            Dirty(itemUid, organHeldItemComponent);
        }

        if (slot.StandsInFor.Count > 0)
        {
            var standsInForComponent = EnsureComp<KsOrganStandsInForComponent>(itemUid);
            standsInForComponent.Categories = new List<ProtoId<OrganCategoryPrototype>>(slot.StandsInFor);
            Dirty(itemUid, standsInForComponent);
        }

        // Takes damage as any organ does. An item that already could keeps its own, and doesn't heal.
        // One left from having been a limb earlier this tick is still stored, but shut down.
        if (!TryComp<DamageableComponent>(itemUid, out var damageableComponent) || damageableComponent.LifeStage > ComponentLifeStage.Running)
        {
            itemLimbComponent.MadeDamageable = true;
            EnsureComp<InjurableComponent>(itemUid);
            EnsureComp<DamageableComponent>(itemUid);
            EnsureComp<KsSelfHealingComponent>(itemUid);
        }

        EnsureComp<KsImproperProstheticComponent>(itemUid);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnAttachmentCancelled(Entity<KsItemLimbComponent> entity, ref KsOrganAttachmentCancelledEvent args)
    {
        if (_organQuery.CompOrNull(entity)?.HierarchyUid == null)
            RevertToItem(entity);
    }

    /// <summary>
    ///     Takes off what made it a limb. Deferred, as it runs from the events of the limb leaving its body. Only the
    ///         server does, as only it made it one: clients get the removals with the limb leaving.
    /// </summary>
    private void RevertToItem(EntityUid uid)
    {
        if (_netManager.IsClient || TerminatingOrDeleted(uid))
            return;

        if (_itemLimbQuery.CompOrNull(uid)?.MadeDamageable == true)
        {
            RemCompDeferred<KsSelfHealingComponent>(uid);
            RemCompDeferred<DamageableComponent>(uid);
            RemCompDeferred<InjurableComponent>(uid);
        }

        RemCompDeferred<KsOrganHeldItemComponent>(uid);
        RemCompDeferred<KsImproperProstheticComponent>(uid);
        RemCompDeferred<KsOrganStandsInForComponent>(uid);
        RemCompDeferred<KsItemLimbComponent>(uid);
        RemCompDeferred<OrganComponent>(uid);
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsItemLimbComponent> entity, ref ComponentStartup args)
    {
        SyncCategory(entity);
    }

    [SubscribeLocalEvent]
    private void OnAfterHandleState(Entity<KsItemLimbComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        SyncCategory(entity);

        if (_organQuery.CompOrNull(entity)?.HierarchyUid is { } bodyUid)
            UpdateVisuals(entity, bodyUid, true);
    }

    private void SyncCategory(Entity<KsItemLimbComponent> entity)
    {
        if (_organQuery.TryComp(entity, out var organComponent))
            _bodyHierarchySystem.KsSetCategory((entity, organComponent), entity.Comp.Category);
    }

    [SubscribeLocalEvent]
    private void OnGotInserted(Entity<KsItemLimbComponent> entity, ref OrganGotInsertedEvent args)
    {
        UpdateVisuals(entity, args.Target, true);
        UpdateBody((args.Target, args.BodyComponent));
    }

    [SubscribeLocalEvent]
    private void OnGotRemoved(Entity<KsItemLimbComponent> entity, ref OrganGotRemovedEvent args)
    {
        UpdateVisuals(entity, args.Target, false);
        UpdateBody((args.Target, args.BodyComponent));
        RevertToItem(entity);
    }

    /// <summary>
    ///     Nothing attaches onto it: it is the end of the limb, with no ankle to take a foot.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCanAttachOrgan(Entity<KsItemLimbComponent> entity, ref CanAttachOrganEvent args)
    {
        args.Cancelled = true;
    }

    /// <summary>
    ///     Shows or hides the limb on its body. Only the client draws anything.
    /// </summary>
    protected virtual void UpdateVisuals(Entity<KsItemLimbComponent> entity, EntityUid bodyUid, bool attached)
    {
    }

    /// <summary>
    ///     Sets how a body stands from the item limbs it has now: the speed of the first one stood on, and the first that
    ///         tramples and is a weapon to hurt whoever is lying underfoot.
    /// </summary>
    private void UpdateBody(Entity<BodyComponent> body)
    {
        if (_gameTiming.ApplyingState || TerminatingOrDeleted(body))
            return;

        float? speedModifier = null;
        EntityUid? trampleLeg = null;

        foreach (var childUid in body.Comp.RecursiveChildUids)
        {
            if (!_itemLimbQuery.TryComp(childUid, out var itemLimbComponent) ||
                !TryGetSlot(body, itemLimbComponent.Category, out var slot))
            {
                continue;
            }

            speedModifier ??= slot.SpeedModifier;

            if (slot.Tramples && _meleeWeaponQuery.HasComp(childUid))
                trampleLeg ??= childUid;
        }

        if (speedModifier == null && trampleLeg == null)
        {
            if (RemComp<KsItemLimbBodyComponent>(body))
            {
                SetTrampleFixture(body, false);
                _movementSpeedSystem.RefreshMovementSpeedModifiers(body);
            }

            return;
        }

        var itemLimbBodyComponent = EnsureComp<KsItemLimbBodyComponent>(body);
        itemLimbBodyComponent.SpeedModifier = speedModifier ?? 1f;
        itemLimbBodyComponent.TrampleLeg = trampleLeg;
        Dirty(body, itemLimbBodyComponent);

        SetTrampleFixture(body, trampleLeg != null);
        _movementSpeedSystem.RefreshMovementSpeedModifiers(body);
    }

    private void SetTrampleFixture(EntityUid bodyUid, bool present)
    {
        var fixture = _fixtureSystem.GetFixtureOrNull(bodyUid, TrampleFixtureId);

        if (present && fixture == null)
        {
            _fixtureSystem.TryCreateFixture(
                bodyUid,
                new PhysShapeCircle(TrampleRadius),
                TrampleFixtureId,
                hard: false,
                collisionMask: (int) CollisionGroup.MobImpassable);
        }
        else if (!present && fixture != null)
        {
            _fixtureSystem.DestroyFixture(bodyUid, TrampleFixtureId);
        }
    }

    [SubscribeLocalEvent]
    private void OnRefreshMovementSpeed(Entity<KsItemLimbBodyComponent> entity, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(entity.Comp.SpeedModifier, entity.Comp.SpeedModifier);
    }

    /// <summary>
    ///     A body standing on a weapon for a leg hurts a mob lying down as it starts to touch it: stepping onto it, or it
    ///         crawling underfoot.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnStartCollide(Entity<KsItemLimbBodyComponent> entity, ref StartCollideEvent args)
    {
        if (_gameTiming.ApplyingState ||
            args.OurFixtureId != TrampleFixtureId ||
            !args.OtherFixture.Hard ||
            entity.Comp.TrampleLeg is not { } legUid ||
            !_meleeWeaponQuery.TryComp(legUid, out var meleeWeaponComponent) ||
            !_mobStateQuery.HasComp(args.OtherEntity) ||
            !_standingSystem.IsDown(args.OtherEntity) ||
            _standingSystem.IsDown(entity.Owner))
        {
            return;
        }

        // As a hit with it: its damage, and the sound of the attack.
        var damage = _meleeWeaponSystem.GetDamage(legUid, entity, meleeWeaponComponent);
        _damageableSystem.TryChangeDamage(args.OtherEntity, damage, origin: entity);
        _meleeSoundSystem.PlayHitSound(args.OtherEntity, entity, SharedMeleeWeaponSystem.GetHighestDamageSound(damage, _prototypeManager), null, meleeWeaponComponent);
    }
}
