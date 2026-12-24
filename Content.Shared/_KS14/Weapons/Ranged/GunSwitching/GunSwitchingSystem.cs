using Content.Shared.Containers.ItemSlots;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Audio.Systems;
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
        // On a client the selected gun may not be here yet; the server's word is good.
        if (_gameTiming.ApplyingState || IsSelectionValid(entity))
            return;

        DebugTools.Assert($"Mismatch in state for gunswitchingcomponent: SelectedSlotId = {entity.Comp.SelectedSlotId}; SelectedUid = {ToPrettyString(entity.Comp.SelectedUid)};");
        entity.Comp.SelectedSlotId = null;
        entity.Comp.SelectedUid = null;
        Dirty(entity);
    }

    /// <summary>
    ///     Whether the selected gun is the one in the selected slot, or neither is set.
    /// </summary>
    private bool IsSelectionValid(Entity<GunSwitchingComponent> entity)
    {
        if (entity.Comp.SelectedSlotId is not { } selectedSlotId)
            return entity.Comp.SelectedUid == null;

        return Exists(entity.Comp.SelectedUid) &&
               _itemSlotsSystem.TryGetSlot(entity.Owner, selectedSlotId, out var slot) &&
               slot.Item == entity.Comp.SelectedUid;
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