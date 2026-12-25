using System.Diagnostics.CodeAnalysis;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Verbs;
using Robust.Shared.Collections;

namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

public sealed partial class GunSwitchingSystem
{
    /// <summary>
    ///     The priority of the last switching verb; those before it go up from here.
    /// </summary>
    private const int LowestVerbPriority = 20;

    [SubscribeLocalEvent]
    private void OnGetVerbs(Entity<GunSwitchingComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (args.CanAccess && args.CanInteract)
            AddSwitchVerbs(entity, args);

        if (entity.Comp.SelectedUid is { } selectedUid)
            RelayGetVerbsEvent(selectedUid, ref args);
    }

    /// <summary>
    ///     A verb for the main gun, unless it is selected, then one for each filled slot that isn't, in order.
    /// </summary>
    private void AddSwitchVerbs(Entity<GunSwitchingComponent> entity, GetVerbsEvent<AlternativeVerb> args)
    {
        if (entity.Comp.Slots.Count == 0)
            return;

        var switchVerbs = new ValueList<AlternativeVerb>(entity.Comp.Slots.Count + 1);
        if (entity.Comp.SelectedUid != null)
            switchVerbs.Add(GetDeselectAltVerb(entity, args.User));

        if (TryComp<ItemSlotsComponent>(entity, out var itemSlotsComponent))
        {
            foreach (var slotId in entity.Comp.Slots)
            {
                if (entity.Comp.SelectedSlotId != slotId &&
                    TryGetSlotAltVerb((entity, entity, itemSlotsComponent), slotId, args.User, out var selectAltVerb))
                    switchVerbs.Add(selectAltVerb);
            }
        }

        for (var i = 0; i < switchVerbs.Count; i++)
        {
            var switchVerb = switchVerbs[i];
            switchVerb.Priority = LowestVerbPriority + switchVerbs.Count - 1 - i;
            args.Verbs.Add(switchVerb);
        }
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
}
