using Content.Shared._KS14.Klovnmed.OrganStandsInFor;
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

    [Dependency] private EntityQuery<KsImproperProstheticComponent> _improperProstheticQuery = default!;
    [Dependency] private EntityQuery<KsOrganStandsInForComponent> _standsInForQuery = default!;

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

    /// <summary>
    ///     Whether <paramref name="organUid"/> is an improper prosthetic doing the job of one of
    ///         <paramref name="requiredCategories"/>: the slot needing them has nothing to be worn on.
    /// </summary>
    private bool IsImproperProstheticFor(EntityUid organUid, OrganComponent organComponent, List<ProtoId<OrganCategoryPrototype>> requiredCategories)
    {
        if (!_improperProstheticQuery.HasComp(organUid))
            return false;

        if (organComponent.Category is { } category && requiredCategories.Contains(category))
            return true;

        if (!_standsInForQuery.TryComp(organUid, out var standsInForComponent))
            return false;

        foreach (var standsInForCategory in standsInForComponent.Categories)
        {
            if (requiredCategories.Contains(standsInForCategory))
                return true;
        }

        return false;
    }

    /// <returns>Whether an improper prosthetic in the body leaves nothing to wear what needs <paramref name="requiredCategories"/> on.</returns>
    private bool IsSlotBlockedByProsthetic(BodyComponent bodyComponent, List<ProtoId<OrganCategoryPrototype>> requiredCategories)
    {
        foreach (var organ in bodyComponent.PresentOrganCategories.Values)
        {
            if (IsImproperProstheticFor(organ, organ.Comp, requiredCategories))
                return true;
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
            (ShouldDisableSlot(requiredCategories, bodyComponent.PresentOrganCategories) ||
             IsSlotBlockedByProsthetic(bodyComponent, requiredCategories)))
        {
            args.Cancel();
            args.Reason = "ks-inventory-component-reason-dismembered";
        }
    }

    [SubscribeLocalEvent]
    private void OnOrganInserted(Entity<InventoryRequiresOrganComponent> entity, ref OrganInsertedIntoEvent args)
    {
        if (_gameTiming.ApplyingState ||
            !_improperProstheticQuery.HasComp(args.Organ) ||
            TerminatingOrDeleted(entity))
        {
            return;
        }

        foreach (var (slotId, requiredCategories) in entity.Comp.Categories)
        {
            if (IsImproperProstheticFor(args.Organ, args.OrganComponent, requiredCategories))
                _inventorySystem.TryUnequip(entity.Owner, slotId, silent: true, force: true, predicted: true);
        }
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
