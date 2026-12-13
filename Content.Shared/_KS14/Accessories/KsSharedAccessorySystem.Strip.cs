using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Localizations;
using Content.Shared.Popups;
using Content.Shared.Strip;
using Content.Shared.Strip.Components;
using Content.Shared.Verbs;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Accessories;

// Putting accessories on and taking them off somebody else's worn jumpsuit: the right-click menu and the strip window.
public abstract partial class KsSharedAccessorySystem
{
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedStrippableSystem _strippableSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;

    /// <summary>
    ///     The accessory holder worn as the wearer's jumpsuit, if any.
    /// </summary>
    public bool TryGetWornHolder(EntityUid wearer, [NotNullWhen(true)] out Entity<KsAccessoryHolderComponent>? holder)
    {
        holder = null;
        var enumerator = _inventorySystem.GetSlotEnumerator(wearer, SlotFlags.INNERCLOTHING);
        while (enumerator.NextItem(out var item))
        {
            if (!TryComp<KsAccessoryHolderComponent>(item, out var holderComponent))
                continue;

            holder = (item, holderComponent);
            return true;
        }

        return false;
    }

    // Both verb events are by-value class events, so these handlers can't take an Entity<T> (RA0054).
    [SubscribeLocalEvent]
    private void OnGetRelayedVerbs(EntityUid uid, KsAccessoryHolderComponent component, InventoryRelayedEvent<GetVerbsEvent<EquipmentVerb>> args)
    {
        AddStripVerbs((uid, component), args.Args);
    }

    // The strip window's right-click menu on the jumpsuit itself.
    [SubscribeLocalEvent]
    private void OnGetEquipmentVerbs(EntityUid uid, KsAccessoryHolderComponent component, GetVerbsEvent<EquipmentVerb> args)
    {
        AddStripVerbs((uid, component), args);
    }

    private void AddStripVerbs(Entity<KsAccessoryHolderComponent> entity, GetVerbsEvent<EquipmentVerb> verbsEvent)
    {
        var user = verbsEvent.User;
        if (!verbsEvent.CanAccess || !verbsEvent.CanInteract || verbsEvent.Hands == null)
            return;

        var wearer = Transform(entity).ParentUid;
        // Your own jumpsuit has plain verbs, which are instant.
        if (user == wearer || !_inventorySystem.InSlotWithFlags(entity.Owner, SlotFlags.INNERCLOTHING))
            return;

        foreach (var accessoryUid in GetAccessories(entity.AsNullable()))
        {
            var accessory = accessoryUid;
            verbsEvent.Verbs.Add(new EquipmentVerb
            {
                Text = Loc.GetString("ks-accessory-detach-verb", ("accessory", AccessoryName(accessory))),
                Priority = 1,
                Act = () => TryStartStripDoAfter(user, entity, accessory, attach: false),
            });
        }

        if (_handsSystem.GetActiveItem(user) is { } held && _accessoryQuery.HasComp(held))
        {
            verbsEvent.Verbs.Add(new EquipmentVerb
            {
                Text = Loc.GetString("ks-accessory-attach-verb", ("accessory", AccessoryName(held))),
                Priority = 1,
                Act = () => TryStartStripDoAfter(user, entity, held, attach: true),
            });
        }
    }

    [SubscribeLocalEvent]
    private void OnStripAccessoryButton(Entity<StrippableComponent> entity, ref KsStripAccessoryButtonPressed args)
    {
        if (args.Actor is not { Valid: true } user
            || !TryGetEntity(args.Accessory, out var accessory)
            || !TryGetWornHolder(entity, out var holder))
            return;

        if (user == entity.Owner)
        {
            if (args.Attach)
                TryAttach(user, holder.Value.AsNullable(), accessory.Value);
            else
                TryDetach(user, holder.Value.AsNullable(), accessory.Value);

            return;
        }

        TryStartStripDoAfter(user, holder.Value, accessory.Value, args.Attach);
    }

    private bool TryStartStripDoAfter(EntityUid user, Entity<KsAccessoryHolderComponent> holder, EntityUid accessory, bool attach)
    {
        if (!_accessoryQuery.TryComp(accessory, out var accessoryComponent))
            return false;

        // Check up front, so the wearer isn't alerted to something that can't happen.
        if (attach)
        {
            if (!_handsSystem.IsHolding(user, accessory))
                return false;

            if (!CanAttach(holder.AsNullable(), (accessory, accessoryComponent), out _))
            {
                TryAttach(user, holder.AsNullable(), (accessory, accessoryComponent)); // refuses, and says why
                return false;
            }
        }
        else if (!_containerSystem.TryGetContainingContainer((accessory, null, null), out var attachedIn) || attachedIn.Owner != holder.Owner)
        {
            return false;
        }

        var wearer = Transform(holder).ParentUid;
        var (time, stealth) = _strippableSystem.GetStripTimeModifiers(user, wearer, accessory, accessoryComponent.StripDelay);
        var args = new DoAfterArgs(EntityManager, user, time, new KsAccessoryDoAfterEvent(attach), holder, wearer, accessory)
        {
            Hidden = stealth,
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
            DistanceThreshold = 2,
            DuplicateCondition = DuplicateConditions.SameTool | DuplicateConditions.SameTarget,
        };

        if (!_doAfterSystem.TryStartDoAfter(args))
            return false;

        if (!stealth)
        {
            _popupSystem.PopupEntity(
                KsPopupMessage.Create("strippable-component-alert-owner-interact", ("user", Identity.Entity(user, EntityManager)), ("item", accessory)),
                wearer,
                wearer,
                PopupType.Large);
        }

        return true;
    }

    [SubscribeLocalEvent]
    private void OnAccessoryDoAfter(Entity<KsAccessoryHolderComponent> entity, ref KsAccessoryDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used is not { } accessory)
            return;

        args.Handled = true;
        if (args.Attach)
            TryAttach(args.User, entity.AsNullable(), accessory);
        else
            TryDetach(args.User, entity.AsNullable(), accessory);
    }

    private string AccessoryName(EntityUid accessory)
    {
        return FormattedMessage.EscapeText(_contentLocalizationManager.GetLocalizedEntityName(accessory, EntityManager, Identity.Name(accessory, EntityManager)));
    }
}
