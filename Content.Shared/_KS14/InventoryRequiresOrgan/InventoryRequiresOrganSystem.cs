using Content.Shared.Body;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.InventoryRequiresOrgan;

public sealed partial class InventoryRequiresOrganSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;

    [Dependency] private EntityQuery<OrganBlocksInventoryComponent> _organBlocksInventoryQuery = default!;

    /// <returns>True if the inventory slot can continue being active.</returns>
    public static bool ShouldDisableSlot(List<ProtoId<OrganCategoryPrototype>> requiredCategories, Dictionary<ProtoId<OrganCategoryPrototype>, Entity<OrganComponent>> presentOrganCategoryCounts)
    {
        // actually a lie because ALL of the required categories must be missing, for this to cancel

        var missingCategories = 0;
        foreach (var requiredCategory in requiredCategories)
        {
            if (presentOrganCategoryCounts.ContainsKey(requiredCategory))
                continue;

            missingCategories++;
        }

        return missingCategories == requiredCategories.Count;
    }

    /// <returns>Whether an organ present in the body blocks <paramref name="slotId"/>.</returns>
    private bool IsSlotBlockedByOrgan(BodyComponent bodyComponent, string slotId)
    {
        foreach (var organ in bodyComponent.PresentOrganCategories.Values)
        {
            if (_organBlocksInventoryQuery.TryComp(organ, out var organBlocksInventoryComponent) &&
                organBlocksInventoryComponent.Slots.Contains(slotId))
            {
                return true;
            }
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnTargetEquippingAttempt(Entity<InventoryRequiresOrganComponent> entity, ref IsEquippingTargetAttemptEvent args)
    {
        if (!TryComp<BodyComponent>(entity, out var bodyComponent))
        {
            if (entity.Comp.Categories.ContainsKey(args.Slot))
                args.Cancel();

            return;
        }

        if (entity.Comp.Categories.TryGetValue(args.Slot, out var requiredCategories) &&
                ShouldDisableSlot(requiredCategories, bodyComponent.PresentOrganCategories) ||
            IsSlotBlockedByOrgan(bodyComponent, args.Slot))
        {
            args.Cancel();
            args.Reason = "ks-inventory-component-reason-dismembered";
        }
    }

    [SubscribeLocalEvent]
    private void OnOrganInserted(Entity<InventoryRequiresOrganComponent> entity, ref OrganInsertedIntoEvent args)
    {
        if (_gameTiming.ApplyingState ||
            !_organBlocksInventoryQuery.TryComp(args.Organ, out var organBlocksInventoryComponent) ||
            TerminatingOrDeleted(entity))
        {
            return;
        }

        foreach (var slotId in organBlocksInventoryComponent.Slots)
            _inventorySystem.TryUnequip(entity.Owner, slotId, silent: true, force: true, predicted: true);
    }

    [SubscribeLocalEvent]
    private void OnOrganRemoved(Entity<InventoryRequiresOrganComponent> entity, ref OrganRemovedFromEvent args)
    {
        if (_gameTiming.ApplyingState)
            return;

        if (args.OrganComponent.Category is not { } removedCategory ||
            TerminatingOrDeleted(entity) ||
            !Transform(entity.Owner).ParentUid.IsValid())
            return;

        foreach (var (slotId, requiredCategories) in entity.Comp.Categories)
        {
            // Losing an organ no slot asks for can't disable one
            if (!requiredCategories.Contains(removedCategory) ||
                !ShouldDisableSlot(requiredCategories, args.BodyComponent.PresentOrganCategories))
                continue;

            _inventorySystem.TryUnequip(entity.Owner, slotId, silent: true, force: true, predicted: true);
        }
    }
}
