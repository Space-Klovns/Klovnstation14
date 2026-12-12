using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Examine;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Localizations;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Accessories;

/// <summary>
///     Attaching accessories to the jumpsuit they are used on, and taking them off again.
/// </summary>
public abstract partial class KsSharedAccessorySystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private ContentLocalizationManager _contentLocalizationManager = default!;
    [Dependency] private EntityQuery<KsAccessoryComponent> _accessoryQuery = default!;

    private static readonly LocId NoSlotReason = "ks-accessory-no-slot";
    private static readonly LocId CategoryFullReason = "ks-accessory-category-full";
    private static readonly LocId TooManyReason = "ks-accessory-too-many";
    private static readonly LocId CannotReason = "ks-accessory-cannot-attach";

    [SubscribeLocalEvent]
    private void OnHolderInit(Entity<KsAccessoryHolderComponent> entity, ref ComponentInit args)
    {
        _containerSystem.EnsureContainer<Container>(entity, entity.Comp.ContainerId);
    }

    // Contained entities are deleted along with their parent before any component shuts down, so this is the
    // one place the accessories can still be put on the floor.
    [SubscribeLocalEvent]
    private void OnHolderTerminating(Entity<KsAccessoryHolderComponent> entity, ref EntityTerminatingEvent args)
    {
        if (!_containerSystem.TryGetContainer(entity, entity.Comp.ContainerId, out var container))
            return;

        var coordinates = _transformSystem.GetMoverCoordinates(entity);
        if (TerminatingOrDeleted(coordinates.EntityId))
            return; // the map or grid is going too, and everything on it with it
        foreach (var accessoryUid in new List<EntityUid>(container.ContainedEntities))
        {
            _containerSystem.Remove(accessoryUid, container, force: true, destination: coordinates);
        }
    }

    [SubscribeLocalEvent]
    private void OnInteractUsing(Entity<KsAccessoryHolderComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled || !_accessoryQuery.HasComp(args.Used))
            return;

        TryAttach(args.User, entity.AsNullable(), args.Used);
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnGetVerbs(Entity<KsAccessoryHolderComponent> entity, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null)
            return;

        // Somebody else's jumpsuit is taken apart through the strip menu instead.
        if (_containerSystem.TryGetContainingContainer((entity, null, null), out var containing)
            && containing.Owner != args.User
            && HasComp<InventoryComponent>(containing.Owner))
            return;

        var user = args.User;
        foreach (var accessoryUid in GetAccessories(entity.AsNullable()))
        {
            var accessory = accessoryUid;
            var name = _contentLocalizationManager.GetLocalizedEntityName(accessory, EntityManager, Identity.Name(accessory, EntityManager));
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString("ks-accessory-detach-verb", ("accessory", name)),
                Act = () => TryDetach(user, entity.AsNullable(), accessory),
                Priority = 1,
            });
        }
    }

    [SubscribeLocalEvent]
    private void OnHolderExamined(Entity<KsAccessoryHolderComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var names = new List<string>();
        foreach (var accessoryUid in GetAccessories(entity.AsNullable()))
        {
            names.Add(FormattedMessage.EscapeText(_contentLocalizationManager.GetLocalizedEntityName(
                accessoryUid, EntityManager, Identity.Name(accessoryUid, EntityManager))));
        }

        if (names.Count == 0)
            return;

        args.PushMarkup(Loc.GetString("ks-accessory-examine-list",
            ("count", names.Count),
            ("list", string.Join(", ", names))));
    }

    /// <summary>
    ///     The accessories currently attached, in container order.
    /// </summary>
    public IReadOnlyList<EntityUid> GetAccessories(Entity<KsAccessoryHolderComponent?> holder)
    {
        if (!Resolve(holder, ref holder.Comp, logMissing: false)
            || !_containerSystem.TryGetContainer(holder, holder.Comp.ContainerId, out var container))
            return [];

        return container.ContainedEntities;
    }

    /// <summary>
    ///     The explicit worn layers for a species, falling back to the default ones, or null if there are none.
    /// </summary>
    public List<PrototypeLayerData>? GetWornVisuals(Entity<KsAccessoryComponent> accessory, string? speciesId)
    {
        if (speciesId != null && accessory.Comp.WornVisuals.TryGetValue(speciesId, out var speciesLayers))
            return speciesLayers;

        return accessory.Comp.WornVisuals.GetValueOrDefault(string.Empty);
    }

    public bool CanAttach(
        Entity<KsAccessoryHolderComponent?> holder,
        Entity<KsAccessoryComponent?> accessory,
        out LocId? reason)
    {
        reason = null;

        if (!Resolve(holder, ref holder.Comp, logMissing: false)
            || !Resolve(accessory, ref accessory.Comp, logMissing: false)
            || !_containerSystem.TryGetContainer(holder, holder.Comp.ContainerId, out var container))
        {
            reason = CannotReason;
            return false;
        }

        if (!holder.Comp.Slots.TryGetValue(accessory.Comp.Category, out var allowed) || allowed <= 0)
        {
            reason = NoSlotReason;
            return false;
        }

        var total = 0;
        var sameCategory = 0;
        foreach (var attached in container.ContainedEntities)
        {
            total++;
            if (_accessoryQuery.TryComp(attached, out var attachedComponent)
                && attachedComponent.Category == accessory.Comp.Category)
                sameCategory++;
        }

        if (sameCategory >= allowed)
        {
            reason = CategoryFullReason;
            return false;
        }

        if (total >= holder.Comp.MaxAccessories)
        {
            reason = TooManyReason;
            return false;
        }

        if (!_containerSystem.CanInsert(accessory, container))
        {
            reason = CannotReason;
            return false;
        }

        var ev = new KsCanAttachAccessoryEvent(holder, accessory);
        RaiseLocalEvent(holder, ref ev);
        RaiseLocalEvent(accessory, ref ev);
        if (ev.Cancelled)
        {
            reason = ev.Reason ?? CannotReason;
            return false;
        }

        return true;
    }

    public bool TryAttach(EntityUid? user, Entity<KsAccessoryHolderComponent?> holder, Entity<KsAccessoryComponent?> accessory)
    {
        if (!Resolve(holder, ref holder.Comp, logMissing: false)
            || !Resolve(accessory, ref accessory.Comp, logMissing: false))
            return false;

        if (!CanAttach(holder, accessory, out var reason))
        {
            if (user != null && reason != null)
            {
                _popupSystem.PopupEntity(
                    KsPopupMessage.Create(
                        reason.Value,
                        ("accessory", accessory.Owner),
                        ("holder", holder.Owner),
                        ("category", KsPopupMessage.Create(CategoryName(accessory.Comp)))),
                    holder,
                    user);
            }

            return false;
        }

        if (!_containerSystem.TryGetContainer(holder, holder.Comp.ContainerId, out var container)
            || !_containerSystem.Insert(accessory.Owner, container))
            return false;

        _audioSystem.PlayPredicted(accessory.Comp.AttachSound, holder, user);
        if (user != null)
        {
            _popupSystem.PopupEntity(
                KsPopupMessage.Create("ks-accessory-attached", ("accessory", accessory.Owner), ("holder", holder.Owner)),
                holder,
                user);
        }

        return true;
    }

    public bool TryDetach(EntityUid? user, Entity<KsAccessoryHolderComponent?> holder, EntityUid accessory)
    {
        if (!Resolve(holder, ref holder.Comp, logMissing: false)
            || !_containerSystem.TryGetContainer(holder, holder.Comp.ContainerId, out var container)
            || !container.Contains(accessory)
            || !_containerSystem.Remove(accessory, container))
            return false;

        if (_accessoryQuery.TryComp(accessory, out var accessoryComponent))
            _audioSystem.PlayPredicted(accessoryComponent.DetachSound, holder, user);

        _handsSystem.PickupOrDrop(user, accessory);

        if (user != null)
        {
            _popupSystem.PopupEntity(
                KsPopupMessage.Create("ks-accessory-detached", ("accessory", accessory), ("holder", holder.Owner)),
                holder,
                user);
        }

        return true;
    }

    private string CategoryName(KsAccessoryComponent accessoryComponent)
    {
        return ProtoMan.Index(accessoryComponent.Category).Name;
    }
}
