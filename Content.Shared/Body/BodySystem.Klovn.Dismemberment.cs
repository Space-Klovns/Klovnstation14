using Content.Shared._KS14.Klovnmed.ItemLimb;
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
                args.Message.AddText(DescribeLimb((entity, visibilityComponent), category, organ.Owner));
                continue;
            }

            if (Loc.TryGetString("ks-body-component-dismemberedcategory-" + category.Id, out var categoryLoc))
                args.Message.AddMarkupOrThrow(Loc.GetString("ks-body-component-dismembered", ("target", entity.Owner), ("category", categoryLoc)));
        }
    }

    /// <summary>
    ///     "He has a human head", by the species of the organ's markings; or, for an item standing in for the limb,
    ///         "he has a chainsaw for a right arm".
    /// </summary>
    private string DescribeLimb(Entity<KsLimbVisibilityComponent> entity, ProtoId<OrganCategoryPrototype> category, EntityUid organUid)
    {
        var limbLoc = entity.Comp.LimbLabelPrefix + category.Id;
        if (HasComp<KsItemLimbComponent>(organUid))
        {
            return Loc.GetString(entity.Comp.StandInMessage,
                ("target", entity.Owner),
                ("organ", organUid),
                ("part", Loc.GetString(limbLoc, ("species", "none"))));
        }

        var species = TryComp<VisualOrganMarkingsComponent>(organUid, out var markingsComponent) &&
            Loc.TryGetString(entity.Comp.SpeciesLabelPrefix + markingsComponent.MarkingData.Group.Id, out var speciesName)
            ? speciesName
            : "none";

        return Loc.GetString(entity.Comp.PresentMessage,
            ("target", entity.Owner),
            ("part", Loc.GetString(limbLoc, ("species", species))));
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
