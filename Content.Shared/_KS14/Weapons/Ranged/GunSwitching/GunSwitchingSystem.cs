using System.Diagnostics.CodeAnalysis;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Containers;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

/// <summary>
///     Fires the gun in one of another gun's slots in its place, such as an underbarrel launcher.
/// </summary>
public sealed partial class GunSwitchingSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private SharedWieldableSystem _wieldableSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;

    [Dependency] private EntityQuery<ActiveGunSwitchingTargetComponent> _activeGunSwitchingTargetQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        // Relay common events
        SubscribeLocalEvent<GunSwitchingComponent, InteractUsingEvent>(RelayEventToSwitchedGunHandled, before: [typeof(SharedGunSystem)]);
        SubscribeLocalEvent<GunSwitchingComponent, InteractHandEvent>(RelayEventToSwitchedGunHandled, before: [typeof(SharedGunSystem)]);
        SubscribeLocalEvent<GunSwitchingComponent, UseInHandEvent>(RelayEventToSwitchedGunHandled, before: [typeof(SharedGunSystem)], after: [typeof(SharedWieldableSystem)]);
    }

    [SubscribeLocalEvent]
    private void OnShotAttempted(Entity<GunSwitchingTargetGunComponent> entity, ref ShotAttemptedEvent args)
    {
        if (args.Cancelled ||
            _activeGunSwitchingTargetQuery.HasComponent(entity))
            return;

        args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnEntRemovedFromContainer(Entity<GunSwitchingComponent> entity, ref EntRemovedFromContainerMessage args)
    {
        // The server already chose what comes next, and that choice is in the state being applied.
        if (_gameTiming.ApplyingState)
            return;

        if (entity.Comp.Slots.Count == 0 ||
            !entity.Comp.Slots.Contains(args.Container.ID))
            return;

        if (Terminating(entity))
        {
            DeselectCurrent(entity!);
            entity.Comp.Slots.Clear();
            return;
        }

        if (entity.Comp.SelectedUid != args.Entity)
            return;

        TryGetNextOption(entity, out var option);
        SelectOption(entity, option);
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<GunSwitchingComponent> entity, ref ComponentStartup args)
    {
        // Ensure validity

        if (entity.Comp.SelectedSlotId is { } selectedSlotId &&
            (!_itemSlotsSystem.TryGetSlot(entity.Owner, selectedSlotId, out var slot) ||
            slot.Item != entity.Comp.SelectedUid))
            goto fuck;

        if (entity.Comp.SelectedUid is { } selectedUid)
        {
            if (entity.Comp.SelectedSlotId == null ||
                !Exists(selectedUid))
                goto fuck;
        }

        return;
    fuck:
        DebugTools.Assert($"Mismatch in state for gunswitchingcomponent: SelectedSlotId = {entity.Comp.SelectedSlotId}; SelectedUid = {ToPrettyString(entity.Comp.SelectedUid)};");
        entity.Comp.SelectedSlotId = null;
        entity.Comp.SelectedUid = null;
        Dirty(entity);
    }

    [SubscribeLocalEvent]
    private void OnGetVerbs(Entity<GunSwitchingComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess ||
            !args.CanInteract ||
            entity.Comp.Slots.Count == 0)
            goto relayLikeNormal;

        // If something is selected, always add the verb to deselect all, first, then add verbs to select all OTHER valid options in order; then relay like normal
        // If nothing is selected, simply add verbs to select all valid options in order; then relay like normal
        // If nothing can be selected, relay like normal

        var reverseVerbList = new ValueList<AlternativeVerb>(entity.Comp.Slots.Count + 1);

        if (entity.Comp.SelectedUid is { })
            reverseVerbList.Add(GetDeselectAltVerb(entity, args.User));

        if (!TryComp<ItemSlotsComponent>(entity, out var itemSlotsComponent))
            goto finishVerbs;

        foreach (var slotId in entity.Comp.Slots)
        {
            if (entity.Comp.SelectedSlotId == slotId ||
                !TryGetSlotAltVerb((entity, entity, itemSlotsComponent), slotId, args.User, out var selectAltVerb))
                continue;

            reverseVerbList.Add(selectAltVerb);
        }

    finishVerbs:
        // add verbs, increasing their priority as they were ordered in reverseVerbList
        var priority = 20; // default
        for (var i = reverseVerbList.Count - 1; i >= 0; i--)
        {
            if (reverseVerbList[i] is not { } altVerb)
                continue;

            altVerb.Priority = priority++;
            args.Verbs.Add(altVerb);
        }

    relayLikeNormal:
        if (entity.Comp.SelectedUid is not { } selectedUid)
            return;

        RelayGetVerbsEvent(selectedUid, ref args);
    }

    private bool TryGetSlotAltVerb(Entity<GunSwitchingComponent, ItemSlotsComponent?> entity, string slotId, EntityUid userUid, [MaybeNullWhen(false)] out AlternativeVerb alternativeVerb)
    {
        if (!_itemSlotsSystem.TryGetSlot(entity, slotId, out var slot, component: entity.Comp2) ||
            slot.Item is not { } itemUid)
        {
            alternativeVerb = null;
            return false;
        }

        alternativeVerb = new AlternativeVerb
        {
            Text = Loc.GetString(entity.Comp1.SwitchMessage, ("gun", itemUid)),
            Act = () => SelectOption((entity.Owner, entity.Comp1), new KsGunSwitchOption(slotId, itemUid), userUid)
        };
        return true;
    }

    private AlternativeVerb GetDeselectAltVerb(Entity<GunSwitchingComponent> entity, EntityUid userUid)
    {
        return new AlternativeVerb
        {
            Text = Loc.GetString(entity.Comp.SwitchMessage, ("gun", entity.Owner)),
            Act = () => SelectOption(entity, default, userUid)
        };
    }

    // Commented out cus.. it just is, ok?
    // [SubscribeLocalEvent]
    // private void OnGetVerbs(Entity<GunSwitchingComponent> entity, ref GetVerbsEvent<InteractionVerb> args)
    // {
    //     if (entity.Comp.SelectedUid is not { } selectedUid)
    //         return;

    //     RelayGetVerbsEvent(selectedUid, ref args);
    // }

    private void RelayGetVerbsEvent<TVerb>(EntityUid relayedUid, ref GetVerbsEvent<TVerb> args) where TVerb : Verb
    {
        var relayedArgs = new GetVerbsEvent<TVerb>(args.User, relayedUid, args.Using, args.Hands, args.CanInteract, args.CanComplexInteract, args.CanAccess, args.ExtraCategories, args.Verbs);
        RaiseLocalEvent(relayedUid, relayedArgs);

        // Shittiest replacement for a regression test there is
        DebugTools.Assert(ReferenceEquals(args.Verbs, relayedArgs.Verbs), "Passed set of Verbs is not the same object as the relayed set of Verbs; they are expected to be. FIX THIS");
    }

    [SubscribeLocalEvent]
    private void OnAfterInteract(Entity<GunSwitchingComponent> entity, ref AfterInteractEvent args)
    {
        if (args.Handled ||
            entity.Comp.SelectedUid is not { } selectedUid)
            return;

        var relayedEv = new AfterInteractEvent(args.User, selectedUid, args.Target, args.ClickLocation, args.CanReach);
        RaiseLocalEvent(selectedUid, relayedEv);
        args.Handled = relayedEv.Handled;
    }

    private void RelayEventToSwitchedGunHandled<TEntityEventArgs>(Entity<GunSwitchingComponent> entity, ref TEntityEventArgs args) where TEntityEventArgs : HandledEntityEventArgs
    {
        if (args.Handled ||
            entity.Comp.SelectedUid is not { } selectedUid)
            return;

        RaiseLocalEvent(selectedUid, ref args);
    }

    /// <summary>
    ///     What comes after the current selection: the next slot with something in it, or the main gun after the last.
    /// </summary>
    /// <param name="requireAmmo">Pass over slots with nothing left to fire. The main gun is never passed over.</param>
    /// <returns>False if the main gun is selected and there is nothing to switch to.</returns>
    public bool TryGetNextOption(Entity<GunSwitchingComponent> entity, out KsGunSwitchOption option, bool requireAmmo = false)
    {
        option = default;
        var selectedIndex = entity.Comp.SelectedSlotId is { } selectedSlotId ? entity.Comp.Slots.IndexOf(selectedSlotId) : -1;
        if (!TryComp<ItemSlotsComponent>(entity, out var itemSlotsComponent))
            return selectedIndex >= 0;

        for (var i = selectedIndex + 1; i < entity.Comp.Slots.Count; i++)
        {
            var slotId = entity.Comp.Slots[i];
            if (!_itemSlotsSystem.TryGetSlot(entity, slotId, out var slot, component: itemSlotsComponent) ||
                slot.Item is not { } gunUid ||
                TerminatingOrDeleted(gunUid) ||
                requireAmmo && !_gunSystem.KsHasLiveAmmo(gunUid))
                continue;

            option = new KsGunSwitchOption(slotId, gunUid);
            return true;
        }

        return selectedIndex >= 0;
    }

    /// <param name="userUid">Who is switching, if anyone is: they hear it.</param>
    private void SelectOption(Entity<GunSwitchingComponent> entity, KsGunSwitchOption option, EntityUid? userUid = null)
    {
        if (userUid != null)
            _audioSystem.PlayPredicted(entity.Comp.Sound, entity, userUid);

        if (option is { SlotId: { } slotId, GunUid: { } gunUid })
            TrySelectOptionInternal(entity!, slotId, gunUid);
        else
            DeselectCurrent(entity!);
    }

    /// <summary>
    ///     Assumes that the specified slot on the component is valid.
    /// </summary>
    public bool TrySelectOption(Entity<GunSwitchingComponent?> entity, int index)
    {
        if (!Resolve(entity, ref entity.Comp) ||
            index < 0 ||
            index >= entity.Comp.Slots.Count)
            return false;

        return TrySelectOption(entity, entity.Comp.Slots[index]);
    }

    /// <summary>
    ///     Assumes that the specified slot on the component is valid.
    ///         Tries to infer the selected UID, if any.
    /// </summary>
    public bool TrySelectOption(Entity<GunSwitchingComponent?> entity, string slotId)
    {
        if (!Resolve(entity, ref entity.Comp) ||
            !_itemSlotsSystem.TryGetSlot(entity, slotId, out var itemSlot) ||
            itemSlot.Item is not { } selectedUid)
            return false;

        return TrySelectOptionInternal(entity!, slotId, selectedUid);
    }

    /// <summary>
    ///     Assumes that the <paramref name="slotId"/> exists on <paramref name="entity"/> and contains
    ///         <paramref name="selectedUid"/>.
    /// </summary>
    private bool TrySelectOptionInternal(Entity<GunSwitchingComponent?> entity, string slotId, EntityUid selectedUid)
    {
        if (!Resolve(entity, ref entity.Comp))
            return false;

        if (entity.Comp.SelectedUid is { } oldSelectedUid)
            DeselectInternal(oldSelectedUid);

        entity.Comp.SelectedSlotId = slotId;
        entity.Comp.SelectedUid = selectedUid;
        Dirty(entity);

        SelectInternal(selectedUid);

        var ev = new GunSwitchedEvent(entity!, selectedUid, slotId);
        RaiseLocalEvent(entity, ref ev);

        return true;
    }

    public bool DeselectCurrent(Entity<GunSwitchingComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp))
            return false;

        if (entity.Comp.SelectedUid is { } oldSelectedUid)
            DeselectInternal(oldSelectedUid);

        entity.Comp.SelectedSlotId = null;
        entity.Comp.SelectedUid = null;
        Dirty(entity);

        var ev = new GunSwitchedEvent(entity!, null, null);
        RaiseLocalEvent(entity, ref ev);

        return true;
    }

    /// <summary>
    ///     Only regards the thing being deselected and nothing else
    /// </summary>
    private void DeselectInternal(EntityUid uid)
    {
        RemComp<ActiveGunSwitchingTargetComponent>(uid);

        if (TryComp<WieldableComponent>(uid, out var wieldableComponent))
            _wieldableSystem.KsSetWieldedUnsafe((uid, wieldableComponent), false);
    }

    /// <summary>
    ///     Only regards the thing being deselected and nothing else
    /// </summary>
    private void SelectInternal(EntityUid uid)
    {
        if (TryComp<WieldableComponent>(uid, out var wieldableComponent))
            _wieldableSystem.KsSetWieldedUnsafe((uid, wieldableComponent), true);

        EnsureComp<ActiveGunSwitchingTargetComponent>(uid);
    }
}