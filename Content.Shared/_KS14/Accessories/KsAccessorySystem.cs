using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Examine;
using Content.Shared.Examine;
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
public sealed partial class KsAccessorySystem : EntitySystem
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
        // A deleted mob or a cremated body takes its clothes, and what is attached to them, along. Only a uniform
        // lost on its own (eaten, butchered, burnt) gives its accessories up.
        for (var parent = Transform(entity).ParentUid; parent.IsValid(); parent = Transform(parent).ParentUid)
        {
            if (TerminatingOrDeleted(parent))
                return;
        }

        DropAccessories(entity);
    }

    // A holder removed from a uniform that lives on would strand its accessories in a container nothing opens.
    [SubscribeLocalEvent]
    private void OnHolderShutdown(Entity<KsAccessoryHolderComponent> entity, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(entity))
            DropAccessories(entity);
    }

    private void DropAccessories(Entity<KsAccessoryHolderComponent> holder)
    {
        if (!_containerSystem.TryGetContainer(holder, holder.Comp.ContainerId, out var container))
            return;

        _containerSystem.EmptyContainer(container, force: true, destination: _transformSystem.GetMoverCoordinates(holder));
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
            var text = Loc.GetString("ks-accessory-detach-verb", ("accessory", GetAccessoryName(accessory)));
            args.Verbs.Add(new Verb
            {
                Text = text,
                Message = FormattedMessage.EscapeText(text), // the tooltip is markup, the label is not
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
            names.Add(FormattedMessage.EscapeText(GetAccessoryName(accessoryUid)));
        }

        if (names.Count == 0)
            return;

        using (args.PushKsGroup(nameof(KsAccessoryHolderComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("ks-accessory-examine-list",
                ("list", string.Join(Loc.GetString("ks-accessory-examine-list-separator"), names))));
        }
    }

    [SubscribeLocalEvent]
    private void OnAccessoryExamined(Entity<KsAccessoryComponent> entity, ref ExaminedEvent args)
    {
        using (args.PushKsGroup(nameof(KsAccessoryComponent), KsExaminePriority.Hint))
        {
            args.PushMarkup(Loc.GetString("ks-accessory-examine-hint"));
        }
    }

    /// <summary>
    ///     The accessory's name as the player's language has it, unescaped: escape it where it goes into markup.
    /// </summary>
    public string GetAccessoryName(EntityUid accessory)
    {
        return _contentLocalizationManager.GetLocalizedEntityName(accessory, EntityManager, MetaData(accessory).EntityName);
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
                PopupAttachRefusal(user.Value, holder.Owner, (accessory.Owner, accessory.Comp), reason.Value);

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

    public bool TryDetach(EntityUid? user, Entity<KsAccessoryHolderComponent?> holder, Entity<KsAccessoryComponent?> accessory)
    {
        if (!Resolve(holder, ref holder.Comp, logMissing: false)
            || !Resolve(accessory, ref accessory.Comp, logMissing: false)
            || !_containerSystem.TryGetContainer(holder, holder.Comp.ContainerId, out var container)
            || !container.Contains(accessory)
            || !_containerSystem.Remove(accessory.Owner, container))
            return false;

        _audioSystem.PlayPredicted(accessory.Comp.DetachSound, holder, user);
        _handsSystem.PickupOrDrop(user, accessory);

        if (user != null)
        {
            _popupSystem.PopupEntity(
                KsPopupMessage.Create("ks-accessory-detached", ("accessory", accessory.Owner), ("holder", holder.Owner)),
                holder,
                user);
        }

        return true;
    }

    private void PopupAttachRefusal(EntityUid user, EntityUid holder, Entity<KsAccessoryComponent> accessory, LocId reason)
    {
        _popupSystem.PopupEntity(
            KsPopupMessage.Create(
                reason,
                ("accessory", accessory.Owner),
                ("holder", holder),
                ("category", KsPopupMessage.Create(CategoryName(accessory.Comp)))),
            holder,
            user);
    }

    private string CategoryName(KsAccessoryComponent accessoryComponent)
    {
        return ProtoMan.Index(accessoryComponent.Category).Name;
    }
}
