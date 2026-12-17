using Content.Shared._KS14.Klovnmed.LimbVisibility;
using Content.Shared.HealthExaminable;
using Content.Shared.Inventory;
using JetBrains.Annotations;
using Robust.Shared.Prototypes;

namespace Content.Shared.Body;

public sealed partial class BodySystem : EntitySystem
{
    [Dependency] private InventorySystem _inventorySystem = default!;

    public void InitializeKlovn()
    {
        SubscribeLocalEvent<BodyComponent, HealthBeingExaminedEvent>(OnHealthBeingExamined);
    }

    /// <summary>
    ///     The health examine itself tells how each limb that can be seen is: what fills it, by name, or that it is
    ///         missing. One hidden by clothing isn't told about (<see cref="KsLimbVisibilityComponent"/>).
    /// </summary>
    private void OnHealthBeingExamined(Entity<BodyComponent> entity, ref HealthBeingExaminedEvent args)
    {
        if (!args.KsDetailed || !TryComp<KsLimbVisibilityComponent>(entity, out var visibilityComponent))
            return;

        foreach (var (category, coveringSlots) in visibilityComponent.CoveredBy)
        {
            if (IsCovered(entity, coveringSlots))
                continue;

            args.Message.PushNewline();

            if (entity.Comp.PresentOrganCategories.TryGetValue(category, out var organ))
            {
                args.Message.AddText(Loc.GetString(visibilityComponent.PresentMessage,
                    ("part", Loc.GetString(visibilityComponent.PartLabelPrefix + category.Id)),
                    ("organ", organ.Owner)));
                continue;
            }

            if (Loc.TryGetString("ks-body-component-dismemberedcategory-" + category.Id, out var categoryLoc))
                args.Message.AddMarkupOrThrow(Loc.GetString("ks-body-component-dismembered", ("target", entity.Owner), ("category", categoryLoc)));
        }
    }

    private bool IsCovered(EntityUid bodyUid, List<string> coveringSlots)
    {
        foreach (var slot in coveringSlots)
        {
            if (_inventorySystem.TryGetSlotEntity(bodyUid, slot, out _))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Relays the given event to organs within an entity that may have a body.
    /// </summary>
    /// <inheritdoc cref="RelayEvent{T}(Entity{BodyComponent}, ref T)"/>
    [PublicAPI]
    public void RelayEventNullable<T>(Entity<BodyComponent?> ent, ref T args) where T : struct
    {
        if (!_bodyQuery.Resolve(ent, ref ent.Comp, logMissing: false))
            return;

        RelayEvent(ent!, ref args);
    }

    /// <inheritdoc cref="RelayEventNullable{T}(Entity{BodyComponent?}, ref T)"/>
    [PublicAPI]
    public void RelayEventNullable<T>(Entity<BodyComponent?> ent, T args) where T : class
    {
        if (!_bodyQuery.Resolve(ent, ref ent.Comp, logMissing: false))
            return;

        RelayEvent(ent!, args);
    }
}
