using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.ConstructionEdgeDialogue;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Body;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.OrganAttachmentOperation;

public sealed partial class OrganAttachmentOperationSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private BodyHierarchySystem _bodyHierarchySystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;

    [Dependency] private EntityQuery<ItemLimb.KsItemLimbComponent> _itemLimbQuery = default!;
    [Dependency] private EntityQuery<OrganComponent> _organQuery = default!;

    private const string AttachPrefix = "attach:";

    /// <summary>
    ///     How much of the damage accumulated is lost every second.
    /// </summary>
    public static readonly TimeSpan ReattachmentDuration = TimeSpan.FromSeconds(3d);

    private bool RaiseCanAttachOrganCancelled(Entity<OrganAttachmentOperationComponent?> entity, ProtoId<OrganCategoryPrototype> category)
    {
        Resolve(entity.Owner, ref entity.Comp, logMissing: false);

        var ev = new CanAttachOrganEvent(false, category, entity.Comp);
        RaiseLocalEvent(entity, ref ev);

        return ev.Cancelled;
    }

    /// <summary>
    ///     Whether <paramref name="usedUid"/> fits on <paramref name="entity"/> as <paramref name="category"/> right now, and
    ///         the container it would go into: the body's own, or that of the organ it is routed onto.
    /// </summary>
    private bool TryGetAttachContainer(
        Entity<OrganAttachmentOperationComponent> entity,
        EntityUid usedUid,
        ProtoId<OrganCategoryPrototype> category,
        [NotNullWhen(true)] out BaseContainer? container)
    {
        container = null;

        if (RaiseCanAttachOrganCancelled(entity!, category) ||
            _bodyHierarchySystem.TryGetOrgan(entity.Owner, category, out _))
        {
            return false;
        }

        var containerUid = entity.Owner;
        if (entity.Comp.OrganRoutes.TryGetValue(category, out var routeCategory))
        {
            if (!_bodyHierarchySystem.TryGetOrgan(entity.Owner, routeCategory, out var routeOrganEntity) ||
                RaiseCanAttachOrganCancelled(routeOrganEntity.Value.Owner, category))
            {
                return false;
            }

            containerUid = routeOrganEntity.Value.Owner;
        }

        return _containerSystem.TryGetContainer(containerUid, BodyHierarchySystem.ConstContainerId, out container) &&
               _containerSystem.CanInsert(usedUid, container);
    }

    private HashSet<ProtoId<OrganCategoryPrototype>> GetApplicableOrganCategories(Entity<OrganAttachmentOperationComponent> entity)
    {
        var ev = new OrganAttachmentGetCategoriesEvent();
        RaiseLocalEvent(entity, ref ev);

        if (ev.Categories is not { } addedCategories)
            return entity.Comp.BaseOrganCategories;

        foreach (var baseCategory in entity.Comp.BaseOrganCategories)
            addedCategories.Add(baseCategory);

        return addedCategories;
    }

    /// <summary>
    ///     Why nothing can be attached to <paramref name="entity"/> now, as its not lying down or the suit in the way, or
    ///         null if something can (<see cref="OrganAttachmentOperationComponent.KsRequireLyingDown"/>,
    ///         <see cref="OrganAttachmentOperationComponent.KsBlockingSlots"/>).
    /// </summary>
    public KsPopupMessage? KsGetPatientBlocker(Entity<OrganAttachmentOperationComponent> entity)
    {
        if (!KsIsLyingAsRequired(entity))
            return KsPopupMessage.Create(entity.Comp.KsNotLyingDownMessage, ("target", entity.Owner));

        if (_inventorySystem.KsTryGetFirstInSlots(entity.Owner, entity.Comp.KsBlockingSlots, out var itemUid))
            return KsPopupMessage.Create(entity.Comp.KsSlotInTheWayMessage, ("target", entity.Owner), ("item", itemUid.Value));

        return null;
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> lies as it must to be operated on, whatever it wears.
    /// </summary>
    public bool KsIsLyingAsRequired(Entity<OrganAttachmentOperationComponent> entity)
    {
        return !entity.Comp.KsRequireLyingDown || _standingStateSystem.IsDown(entity.Owner);
    }

    /// <summary>
    ///     The categories <paramref name="usedUid"/> could be attached to <paramref name="entity"/> as, best first: an
    ///         organ's own, or, for anything else, what <see cref="KsOrganAttachmentGetCategoryEvent"/> makes of it.
    /// </summary>
    /// <param name="isOrgan">Whether it is an organ already, rather than something that would be made into one.</param>
    public List<ProtoId<OrganCategoryPrototype>> GetUsedCategories(Entity<OrganAttachmentOperationComponent> entity, EntityUid usedUid, out bool isOrgan)
    {
        var categories = GetApplicableOrganCategories(entity);
        var found = new List<ProtoId<OrganCategoryPrototype>>();
        isOrgan = _organQuery.TryGetComponent(usedUid, out var organComponent) && !_itemLimbQuery.HasComp(usedUid);

        if (isOrgan)
        {
            // One still in a body is that body's, as food for a hand is fed with rather than attached.
            if (organComponent is { HierarchyUid: null, Category: { } organCategory } &&
                categories.Contains(organCategory))
            {
                found.Add(organCategory);
            }

            return found;
        }

        // An item limb on its way in, or still in a body, isn't attached again.
        if (organComponent != null)
            return found;

        var ev = new KsOrganAttachmentGetCategoryEvent(entity, categories, found);
        RaiseLocalEvent(usedUid, ref ev);
        return found;
    }

    [SubscribeLocalEvent(before: [typeof(Nutrition.EntitySystems.IngestionSystem)])]
    private void OnInteractUsing(Entity<OrganAttachmentOperationComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        var categories = GetUsedCategories(entity, args.Used, out var isOrgan);
        if (categories.Count == 0)
            return;

        args.Handled = TryStartAttach(entity, args.User, args.Used, categories[0], isOrgan);
    }

    /// <summary>
    ///     Starts attaching <paramref name="usedUid"/> to <paramref name="entity"/> as <paramref name="category"/>, if it
    ///         fits there now.
    /// </summary>
    /// <returns>False if it doesn't fit, which the user is told.</returns>
    public bool TryStartAttach(Entity<OrganAttachmentOperationComponent> entity, EntityUid userUid, EntityUid usedUid, ProtoId<OrganCategoryPrototype> category, bool isOrgan)
    {
        if (KsGetPatientBlocker(entity) is { } blocker)
        {
            _popupSystem.PopupEntity(blocker, entity.Owner, userUid);
            return false;
        }

        if (!TryGetAttachContainer(entity, usedUid, category, out _))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-organ-attachment-operation-wontfit"), entity.Owner, userUid);
            return false;
        }

        var started = _doAfterSystem.TryStartDoAfter(new DoAfterArgs(EntityManager, userUid, ReattachmentDuration, new OrganAttachmentDoAfterEvent(category), entity.Owner, entity.Owner, used: usedUid)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
            BreakOnDropItem = false,
            AttemptFrequency = AttemptFrequency.EveryTick,
        });

        if (started && !isOrgan && _netManager.IsServer)
        {
            var startedEv = new KsOrganAttachmentStartedEvent(entity.Owner, category);
            RaiseLocalEvent(usedUid, ref startedEv);
        }

        return true;
    }

    /// <summary>
    ///     The surgery menu offers inserting what the user holds as each part it could go in as, under that body part.
    ///         Clothing in the way still shows them, and picking one says what is in the way.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetMenuOptions(Entity<OrganAttachmentOperationComponent> entity, ref KsConstructionEdgeMenuGetExtraOptionsEvent args)
    {
        if (!_handsSystem.TryGetActiveItem(args.User, out var heldUid))
            return;

        var categories = GetUsedCategories(entity, heldUid.Value, out _);
        if (categories.Count == 0 ||
            !KsIsLyingAsRequired(entity))
            return;

        var heldNetUid = GetNetEntity(heldUid.Value);
        foreach (var category in categories)
        {
            args.Options.Add(new KsConstructionEdgeMenuOption(
                AttachPrefix + category.Id,
                entity.Comp.KsAttachLabel,
                Icon: entity.Comp.KsInsertIcon,
                Item: heldNetUid,
                Part: entity.Comp.KsPartLabelPrefix + category.Id,
                Group: entity.Comp.KsCategoryGroups.GetValueOrDefault(category)));
        }
    }

    [SubscribeLocalEvent]
    private void OnMenuSelected(Entity<OrganAttachmentOperationComponent> entity, ref KsConstructionEdgeMenuExtraSelectedEvent args)
    {
        if (!args.Id.StartsWith(AttachPrefix) ||
            !_handsSystem.TryGetActiveItem(args.User, out var heldUid))
        {
            return;
        }

        ProtoId<OrganCategoryPrototype> category = args.Id[AttachPrefix.Length..];
        var categories = GetUsedCategories(entity, heldUid.Value, out var isOrgan);

        if (categories.Contains(category))
            TryStartAttach(entity, args.User, heldUid.Value, category, isOrgan);
    }

    // It stops the moment it stops being possible: someone else put one on first, the patient got up, the limb it goes
    //      onto came off.
    [SubscribeLocalEvent]
    private void OnDoAfterAttempt(Entity<OrganAttachmentOperationComponent> entity, ref DoAfterAttemptEvent<OrganAttachmentDoAfterEvent> args)
    {
        if (args.Event.Used is not { } usedUid)
            return;

        if (KsGetPatientBlocker(entity) != null ||
            !TryGetAttachContainer(entity, usedUid, args.Event.Category, out _))
        {
            args.Cancel();
        }
    }

    [SubscribeLocalEvent]
    private void OnDoAfter(Entity<OrganAttachmentOperationComponent> entity, ref OrganAttachmentDoAfterEvent args)
    {
        if (args.Used is not { } usedUid)
            return;

        if (args.Cancelled ||
            !TryGetAttachContainer(entity, usedUid, args.Category, out var container) ||
            !_containerSystem.Insert(usedUid, container))
        {
            if (_netManager.IsServer)
            {
                var cancelledEv = new KsOrganAttachmentCancelledEvent();
                RaiseLocalEvent(usedUid, ref cancelledEv);
            }

            return;
        }

        _popupSystem.PopupEntity(
            KsPopupMessage.Create("ks-organ-attachment-operation-inserted",
                ("organ", usedUid),
                ("target", Identity.Entity(entity.Owner, EntityManager))
            ), entity.Owner, args.User);
    }
}
