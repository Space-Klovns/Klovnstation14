using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.DoAfter;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Strip;
using Content.Shared.Strip.Components;
using Content.Shared.Verbs;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Accessories;

// Putting accessories on and taking them off somebody else's worn jumpsuit: the right-click menu and the strip window.
public sealed partial class KsAccessorySystem
{
    private const float StripDistance = 2f; // as ToggleableClothingSystem's strip do-after

    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedStrippableSystem _strippableSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;

    /// <summary>
    ///     The accessory holder worn as the wearer's jumpsuit, if any.
    /// </summary>
    public bool TryGetWornHolder(EntityUid wearer, out Entity<KsAccessoryHolderComponent> holder)
    {
        holder = default;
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
        if (!verbsEvent.CanAccess || !verbsEvent.CanInteract || verbsEvent.Hands == null)
            return;

        var user = verbsEvent.User;
        var wearer = Transform(entity).ParentUid;
        // Your own jumpsuit has plain verbs, which are instant.
        if (user == wearer || !_inventorySystem.InSlotWithFlags(entity.Owner, SlotFlags.INNERCLOTHING))
            return;

        foreach (var accessoryUid in GetAccessories(entity.AsNullable()))
        {
            var accessory = accessoryUid;
            var text = Loc.GetString("ks-accessory-detach-verb", ("accessory", GetAccessoryName(accessory)));
            verbsEvent.Verbs.Add(new EquipmentVerb
            {
                Text = text,
                Message = FormattedMessage.EscapeText(text), // the tooltip is markup, the label is not
                Priority = 1,
                Act = () => TryStartStripDoAfter(user, entity, accessory, attach: false),
            });
        }

        if (_handsSystem.GetActiveItem(user) is { } held && _accessoryQuery.HasComp(held))
        {
            var text = Loc.GetString("ks-accessory-attach-verb", ("accessory", GetAccessoryName(held)));
            verbsEvent.Verbs.Add(new EquipmentVerb
            {
                Text = text,
                Message = FormattedMessage.EscapeText(text),
                Priority = 1,
                Act = () => TryStartStripDoAfter(user, entity, held, attach: true),
            });
        }
    }

    [SubscribeLocalEvent]
    private void OnStripAccessoryButton(Entity<StrippableComponent> entity, ref KsStripAccessoryButtonPressed args)
    {
        if (args.Actor is not { Valid: true } user
            || !_actionBlockerSystem.CanComplexInteract(user)
            || !TryGetWornHolder(entity, out var holder))
            return;

        // The client names only what to take off; what goes on is whatever the user holds, never an entity it picks.
        var attach = args.Accessory == null;
        EntityUid accessory;
        if (attach)
        {
            if (_handsSystem.GetActiveItem(user) is not { } held || !_accessoryQuery.HasComp(held))
            {
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-accessory-attach-nothing-held"), entity, user);
                return;
            }

            accessory = held;
        }
        else if (!TryGetEntity(args.Accessory, out var detached))
        {
            return;
        }
        else
        {
            accessory = detached.Value;
        }

        if (user == entity.Owner)
        {
            if (attach)
                TryAttach(user, holder.AsNullable(), accessory);
            else
                TryDetach(user, holder.AsNullable(), accessory);

            return;
        }

        TryStartStripDoAfter(user, holder, accessory, attach);
    }

    private bool TryStartStripDoAfter(EntityUid user, Entity<KsAccessoryHolderComponent> holder, Entity<KsAccessoryComponent?> accessory, bool attach)
    {
        if (!Resolve(accessory, ref accessory.Comp, logMissing: false))
            return false;

        // Check up front, so the wearer isn't alerted to something that can't happen.
        if (attach)
        {
            if (_handsSystem.GetActiveItem(user) != accessory.Owner)
                return false;

            if (!CanAttach(holder.AsNullable(), accessory, out var reason))
            {
                if (reason != null)
                    PopupAttachRefusal(user, holder, (accessory.Owner, accessory.Comp), reason.Value);

                return false;
            }
        }
        else if (!_containerSystem.TryGetContainingContainer((accessory.Owner, null, null), out var attachedIn) || attachedIn.Owner != holder.Owner)
        {
            return false;
        }

        var wearer = Transform(holder).ParentUid;
        var (time, stealth) = _strippableSystem.GetStripTimeModifiers(user, wearer, accessory, accessory.Comp.StripDelay);
        var args = new DoAfterArgs(EntityManager, user, time, new KsAccessoryDoAfterEvent(attach), holder, wearer, accessory.Owner)
        {
            Hidden = stealth,
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
            DistanceThreshold = StripDistance,
            DuplicateCondition = DuplicateConditions.SameTool | DuplicateConditions.SameTarget,
        };

        if (!_doAfterSystem.TryStartDoAfter(args))
            return false;

        if (!stealth)
        {
            _popupSystem.PopupEntity(
                KsPopupMessage.Create("strippable-component-alert-owner-interact", ("user", Identity.Entity(user, EntityManager)), ("item", accessory.Owner)),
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
        // Whatever was held when it started is not necessarily in the hand any more.
        if (args.Attach && !_handsSystem.IsHolding(args.User, accessory))
            return;

        if (args.Attach)
            TryAttach(args.User, entity.AsNullable(), accessory);
        else
            TryDetach(args.User, entity.AsNullable(), accessory);
    }
}
