using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Hierarchy;
using Content.Shared._KS14.Klovnmed.OrganStandsInFor;
using Content.Shared.Body;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Klovnmed;

public sealed partial class BodyHierarchySystem : BaseHierarchySystem<BodyComponent, OrganComponent>
{
    [Dependency] private IGameTiming _gameTiming = default!;

    [Dependency] private EntityQuery<KsOrganStandsInForComponent> _standsInForQuery = default!;

    public const string ConstContainerId = "body_organs"; // for compatibility

    public override void Initialize()
    {
        base.Initialize();
        ContainerId = ConstContainerId;
    }

    /// <returns>True if the entity was found.</returns>
    public bool TryGetOrgan(Entity<BodyComponent?> entity, ProtoId<OrganCategoryPrototype> category, [NotNullWhen(true)] out Entity<OrganComponent>? organEntity)
    {
        if (!HierarchyQuery.Resolve(entity, ref entity.Comp, logMissing: false) ||
            !entity.Comp.PresentOrganCategories.TryGetValue(category, out var foundOrganEntity))
        {
            organEntity = null;
            return false;
        }

        organEntity = foundOrganEntity;
        return true;
    }

    /// <summary>
    ///     Sets the category of an organ made at runtime, as an item made into a limb. Categories are prototype data and
    ///         aren't networked, so each side sets it, and a client may only learn it once the organ is in a body.
    /// </summary>
    public void KsSetCategory(Entity<OrganComponent> entity, ProtoId<OrganCategoryPrototype>? category)
    {
        if (entity.Comp.Category == category)
            return;

        if (entity.Comp.HierarchyUid is { } bodyUid && HierarchyQuery.TryComp(bodyUid, out var bodyComponent))
        {
            if (entity.Comp.Category is { } oldCategory &&
                bodyComponent.PresentOrganCategories.TryGetValue(oldCategory, out var present) &&
                present.Owner == entity.Owner)
            {
                bodyComponent.PresentOrganCategories.Remove(oldCategory);
            }

            if (category is { } newCategory)
                bodyComponent.PresentOrganCategories[newCategory] = entity;
        }

        entity.Comp.Category = category;
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> has an organ of <paramref name="category"/>, or one standing in for it
    ///         (<see cref="KsOrganStandsInForComponent"/>).
    /// </summary>
    public bool HasOrganOrStandIn(Entity<BodyComponent?> entity, ProtoId<OrganCategoryPrototype> category)
    {
        if (!HierarchyQuery.Resolve(entity, ref entity.Comp, logMissing: false))
            return false;

        if (entity.Comp.PresentOrganCategories.ContainsKey(category))
            return true;

        foreach (var organ in entity.Comp.PresentOrganCategories.Values)
        {
            if (_standsInForQuery.TryComp(organ, out var standsInForComponent) &&
                standsInForComponent.Categories.Contains(category))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="organ"/> is of one of <paramref name="categories"/>, or stands in for one
    ///         (<see cref="KsOrganStandsInForComponent"/>).
    /// </summary>
    public bool OrganFillsAny(Entity<OrganComponent> organ, ICollection<ProtoId<OrganCategoryPrototype>> categories)
    {
        if (organ.Comp.Category is { } category && categories.Contains(category))
            return true;

        if (!_standsInForQuery.TryComp(organ, out var standsInForComponent))
            return false;

        foreach (var standsInForCategory in standsInForComponent.Categories)
        {
            if (categories.Contains(standsInForCategory))
                return true;
        }

        return false;
    }

    /// <returns>True if the body was found.</returns>
    public bool TryGetBody(Entity<OrganComponent?> entity, [NotNullWhen(true)] out Entity<BodyComponent>? bodyEntity)
    {
        if (!ElementQuery.Resolve(entity, ref entity.Comp, logMissing: false) ||
            entity.Comp.HierarchyUid is not { } bodyUid)
        {
            bodyEntity = null;
            return false;
        }

        bodyEntity = (bodyUid, HierarchyQuery.GetComponent(bodyUid));
        return true;
    }

    [SubscribeLocalEvent]
    private void OnOrganElementRemovingAttempt(Entity<OrganComponent> entity, ref ContainerIsRemovingAttemptEvent args)
    {
        if (args.Container.ID != ConstContainerId)
            return;

        if (_gameTiming.ApplyingState)
            return;

        // i just want contents to be visible not removable. Still interactable and whatnot doe
        args.Cancel();
    }

    /// <summary>
    ///     Keeps <see cref="BodyComponent.RecursiveChildUids"/> sorted by net id. It is not networked: the client rebuilds
    ///         it from container events, in whatever order its entity states are applied, so appending would leave the
    ///         two sides with different orders. Anything that picks from the list by index in predicted code, such as
    ///         which part a dismemberment takes, needs both to agree, and net ids are the one order they share.
    /// </summary>
    protected override void InsertRecursiveChild(Entity<BodyComponent> hierarchyEntity, EntityUid addedUid)
    {
        var childUids = hierarchyEntity.Comp.RecursiveChildUids;
        var addedId = GetNetEntity(addedUid).Id;

        // Binary search for the first child with a larger net id.
        var low = 0;
        var high = childUids.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (GetNetEntity(childUids[middle]).Id < addedId)
                low = middle + 1;
            else
                high = middle;
        }

        childUids.Insert(low, addedUid);
    }

    protected override void AddElementToHierarchy(Entity<BodyComponent> hierarchyEntity, Entity<OrganComponent> addedEntity)
    {
        base.AddElementToHierarchy(hierarchyEntity, addedEntity);

        if (addedEntity.Comp.Category is { } addedCategory)
        {
            if (hierarchyEntity.Comp.PresentOrganCategories.ContainsKey(addedCategory))
            {
                DebugTools.Assert($"Organ category {addedCategory.Id} is already present in entity {ToPrettyString(hierarchyEntity)}! Added organ: {ToPrettyString(addedEntity)}");
                Log.Error($"Organ category {addedCategory.Id} is already present in entity {ToPrettyString(hierarchyEntity)}! Added organ: {ToPrettyString(addedEntity)}");
            }

            hierarchyEntity.Comp.PresentOrganCategories[addedCategory] = addedEntity;
        }

        var body = new OrganInsertedIntoEvent(addedEntity, hierarchyEntity, addedEntity);
        RaiseLocalEvent(hierarchyEntity, ref body);

        var ev = new OrganGotInsertedEvent(hierarchyEntity, hierarchyEntity, addedEntity);
        RaiseLocalEvent(addedEntity, ref ev);
    }

    protected override void RemoveElementFromHierarchy(Entity<BodyComponent> hierarchyEntity, Entity<OrganComponent> removedEntity)
    {
        base.RemoveElementFromHierarchy(hierarchyEntity, removedEntity);

        // lets just make the jolly assumption that an organs category wont change for no reason while its inside
        if (removedEntity.Comp.Category is { } removedCategory)
            hierarchyEntity.Comp.PresentOrganCategories.Remove(removedCategory);

        var body = new OrganRemovedFromEvent(removedEntity, hierarchyEntity, removedEntity);
        RaiseLocalEvent(hierarchyEntity, ref body);

        var ev = new OrganGotRemovedEvent(hierarchyEntity, hierarchyEntity, removedEntity);
        RaiseLocalEvent(removedEntity, ref ev);
    }
}
