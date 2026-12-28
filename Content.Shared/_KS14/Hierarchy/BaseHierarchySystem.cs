using System.Diagnostics.CodeAnalysis;
using Robust.Shared.Containers;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;

namespace Content.Shared._KS14.Hierarchy;

public abstract partial class BaseHierarchySystem<THierarchyComp, TElementComp> : EntitySystem
    where THierarchyComp : Component, IHierarchyComponent
    where TElementComp : Component, IHierarchyElementComponent
{
    [Dependency] protected SharedContainerSystem ContainerSystem = default!;

    /// <summary>
    ///     Must be set on initialisation.
    /// </summary>
    [Access(Other = AccessPermissions.Read)]
    public string ContainerId = "hierarchy_container";

    protected EntityQuery<THierarchyComp> HierarchyQuery;
    protected EntityQuery<TElementComp> ElementQuery;

    public override void Initialize()
    {
        base.Initialize();

        HierarchyQuery = GetEntityQuery<THierarchyComp>();
        ElementQuery = GetEntityQuery<TElementComp>();

        SubscribeLocalEvent<THierarchyComp, ComponentAdd>(OnHierarchyAdd);
        SubscribeLocalEvent<TElementComp, ComponentAdd>(OnElementAdd);

        SubscribeLocalEvent<THierarchyComp, ComponentInit>(OnHierarchyInit);
        SubscribeLocalEvent<TElementComp, ComponentInit>(OnElementInit);

        // FYI EntityTerminatingEvent is raised before things get detached etc.
        SubscribeLocalEvent<THierarchyComp, EntityTerminatingEvent>(OnHierarchyTerminating);
        SubscribeLocalEvent<THierarchyComp, ComponentShutdown>(OnHierarchyShutdown);
        SubscribeLocalEvent<TElementComp, EntityTerminatingEvent>(OnElementTerminating);

        SubscribeLocalEvent<THierarchyComp, EntRemovedFromContainerMessage>(OnElementRemovedFromHierarchy);
        SubscribeLocalEvent<TElementComp, EntRemovedFromContainerMessage>(OnElementRemovedFromElement);
        SubscribeLocalEvent<TElementComp, EntGotInsertedIntoContainerMessage>(OnElementGotInsertedIntoContainer);

        SubscribeLocalEvent<TElementComp, ComponentShutdown>(OnElementShutdown);
    }

    // Bookkeeping is skipped for anything being deleted: the engine flags a terminating entity before raising
    //      EntityTerminatingEvent, and its children only after, so a hierarchy being deleted ignores its elements
    //      leaving it one by one rather than updating itself for each.

    public bool TryGetHierarchyEntityOfElement(Entity<TElementComp?> elementEntity, [NotNullWhen(true)] out Entity<THierarchyComp>? hierarchyEntity)
    {
        if (!ElementQuery.Resolve(elementEntity, ref elementEntity.Comp) ||
            elementEntity.Comp.HierarchyUid is not { } hierarchyUid)
        {
            hierarchyEntity = null;
            return false;
        }

        hierarchyEntity = (hierarchyUid, HierarchyQuery.GetComponent(hierarchyUid));
        return true;
    }

    private void UpdateElementChildrenNewHierarchy(Entity<TElementComp> elementEntity, EntityUid? newHierarchyUid)
    {
        if (elementEntity.Comp.HierarchyUid is { } oldHierarchyUid)
            RemoveElementFromHierarchy((oldHierarchyUid, HierarchyQuery.GetComponent(oldHierarchyUid)), elementEntity);

        Entity<THierarchyComp>? newHierarchyEntity = newHierarchyUid == null ? null : (newHierarchyUid.Value, HierarchyQuery.GetComponent(newHierarchyUid.Value));
        if (newHierarchyEntity is { })
            AddElementToHierarchy(newHierarchyEntity.Value, elementEntity);

        elementEntity.Comp.HierarchyUid = newHierarchyUid;
        foreach (var childUid in elementEntity.Comp.ChildUids)
            RecursivelyUpdateDescendants(
                (childUid, ElementQuery.GetComponent(childUid)),
                newHierarchyEntity
            );
    }

    private void OnElementRemovedFromHierarchy(Entity<THierarchyComp> parentHierarchyEntity, ref EntRemovedFromContainerMessage args)
    {
        // An element whose component went first, as a client may apply it, left the hierarchy then (OnElementShutdown).
        if (args.Container.ID != ContainerId ||
            TerminatingOrDeleted(parentHierarchyEntity.Owner) ||
            !ElementQuery.TryGetComponent(args.Entity, out var elementComponent))
            return;

        UpdateElementChildrenNewHierarchy((args.Entity, elementComponent), null);
    }

    private void OnElementRemovedFromElement(Entity<TElementComp> parentElementEntity, ref EntRemovedFromContainerMessage args)
    {
        // Remember that it is still possible and allowed for elements to be deleted (and thus the children+subchildren of that element) while inside a hierarchy

        if (args.Container.ID != ContainerId)
            return;

        if (!TerminatingOrDeleted(parentElementEntity.Owner))
            RemoveDirectChild(parentElementEntity, args.Entity);

        if (parentElementEntity.Comp.HierarchyUid is { } hierarchyUid &&
            HierarchyQuery.HasComponent(hierarchyUid) &&
            !TerminatingOrDeleted(hierarchyUid) &&
            ElementQuery.TryGetComponent(args.Entity, out var elementComponent))
            UpdateElementChildrenNewHierarchy((args.Entity, elementComponent), null);
    }

    private void OnElementGotInsertedIntoContainer(Entity<TElementComp> elementEntity, ref EntGotInsertedIntoContainerMessage args)
    {
        JoinContainer(elementEntity, args.Container);
    }

    /// <summary>
    ///     Takes an element in <paramref name="container"/> into the hierarchy that container belongs to, if it is a
    ///         hierarchy container.
    /// </summary>
    private void JoinContainer(Entity<TElementComp> elementEntity, BaseContainer container)
    {
        if (container.ID != ContainerId)
            return;

        elementEntity.Comp.Container = ContainerSystem.EnsureContainer<Container>(elementEntity.Owner, ContainerId);
        var newParentUid = container.Owner;
        if (HierarchyQuery.HasComponent(newParentUid)) // use new hierarchy parent as hierarchy
        {
            if (newParentUid == elementEntity.Comp.HierarchyUid)
                return;

            UpdateElementChildrenNewHierarchy(elementEntity, newParentUid);
        }
        else if (ElementQuery.TryGetComponent(newParentUid, out var newElementParentComponent)) // use hierarchy of new element parent
        {
            if (newParentUid == newElementParentComponent.HierarchyUid ||
                newElementParentComponent.ChildUids.Contains(elementEntity.Owner)) // already taken in, when it was made an element
                return;

            UpdateElementChildrenNewHierarchy(elementEntity, newElementParentComponent.HierarchyUid);
            AddDirectChild((newParentUid, newElementParentComponent), elementEntity);
        }
        else
            throw new InvalidOperationException("Hierarchy element got into some bullshit container with valid container id but neither a hierarchy nor element component and we are just bailing");
    }

    private void OnHierarchyAdd(Entity<THierarchyComp> hierarchyEntity, ref ComponentAdd args)
    {
        hierarchyEntity.Comp.RecursiveChildUids ??= [];
    }

    private void OnElementAdd(Entity<TElementComp> elementEntity, ref ComponentAdd args)
    {
        elementEntity.Comp.HierarchyUid ??= null;
        elementEntity.Comp.ChildUids ??= [];
    }

    private void OnHierarchyInit(Entity<THierarchyComp> hierarchyEntity, ref ComponentInit args)
    {
        hierarchyEntity.Comp.Container = ContainerSystem.EnsureContainer<Container>(hierarchyEntity.Owner, ContainerId);
    }

    private void OnElementInit(Entity<TElementComp> elementEntity, ref ComponentInit args)
    {
        elementEntity.Comp.Container = ContainerSystem.EnsureContainer<Container>(elementEntity.Owner, ContainerId);

        // Made an element while already inside a hierarchy, as an item turned into an organ in place: the client can
        // get the container's state before the component's, so nothing else would add it.
        if (ContainerSystem.TryGetContainingContainer(elementEntity.Owner, out var container))
            JoinContainer(elementEntity, container);
    }

    private void OnElementShutdown(Entity<TElementComp> elementEntity, ref ComponentShutdown args)
    {
        if (elementEntity.Comp.HierarchyUid is not { } hierarchyUid)
            return;

        if (TerminatingOrDeleted(hierarchyUid) ||
            !HierarchyQuery.TryGetComponent(hierarchyUid, out var hierarchyComponent))
            return;

        // The component going while the element is still in the hierarchy, as a client may apply it in the same state
        //      as the element leaving, takes the element out properly. One being deleted left on terminating.
        if (!TerminatingOrDeleted(elementEntity.Owner) &&
            hierarchyComponent.RecursiveChildUids.Contains(elementEntity))
        {
            RemoveElementFromHierarchy((hierarchyUid, hierarchyComponent), elementEntity);
            elementEntity.Comp.HierarchyUid = null;
            return;
        }

        hierarchyComponent.RecursiveChildUids.Remove(elementEntity);
        // Removal from any parent element (if present) is handled by containers and whatnot
    }

    protected virtual void OnHierarchyTerminating(Entity<THierarchyComp> hierarchyEntity, ref EntityTerminatingEvent args)
    {
        // IIRC, this is to prevent a tree-update spam as each of the entity's children get detached to nullspace.
        hierarchyEntity.Comp.RecursiveChildUids.Clear();
    }

    protected virtual void OnElementTerminating(Entity<TElementComp> elementEntity, ref EntityTerminatingEvent args)
    {
        elementEntity.Comp.ChildUids.Clear();

        // Only raise events if the hierarchy also still exists
        if (elementEntity.Comp.HierarchyUid is { } hierarchyUid &&
            HierarchyQuery.TryGetComponent(hierarchyUid, out var hierarchyComponent) &&
            !TerminatingOrDeleted(hierarchyUid))
        {
            RemoveElementFromHierarchy((hierarchyUid, hierarchyComponent), elementEntity);

            // It has left: being detached from its container, later in the deletion, is not leaving again.
            elementEntity.Comp.HierarchyUid = null;
        }
    }

    private void OnHierarchyShutdown(Entity<THierarchyComp> hierarchyEntity, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(hierarchyEntity.Owner))
            return;

        for (var i = hierarchyEntity.Comp.RecursiveChildUids.Count - 1; i > -1; i--)
        {
            var childUid = hierarchyEntity.Comp.RecursiveChildUids[i];
            if (!ElementQuery.TryGetComponent(childUid, out var elementComponent))
            {
                hierarchyEntity.Comp.RecursiveChildUids.RemoveAt(i);
                continue;
            }

            elementComponent.HierarchyUid = null;
            RemoveElementFromHierarchy(hierarchyEntity, (childUid, elementComponent));
        }
    }

    /// <summary>
    ///     Called when the entitys <see cref="THierarchyComp.RecursiveChildUids"/> was updated.
    ///         Not called when state is being applied.
    /// </summary>
    protected virtual void UpdateHierarchyEntityState(Entity<THierarchyComp> entity) { }

    /// <summary>
    ///     Called when the entitys <see cref="TElementComp.ChildUids"/> was updated.
    ///         Not called when state is being applied.
    /// </summary>
    protected virtual void UpdateElementEntityChildren(Entity<TElementComp> entity) { }

    /// <summary>
    ///     Called when the entitys <see cref="TElementComp.HierarchyUid"/> was updated.
    ///         Not called when state is being applied.
    /// </summary>
    protected virtual void UpdateElementEntityHierarchy(Entity<TElementComp> entity) { }

    /// <summary>
    ///     Puts a newly added element into <see cref="THierarchyComp.RecursiveChildUids"/>. Appends by default; override
    ///         to keep the list in some order. The only way an element goes in: removals keep the order there is.
    /// </summary>
    protected virtual void InsertRecursiveChild(Entity<THierarchyComp> hierarchyEntity, EntityUid addedUid)
    {
        hierarchyEntity.Comp.RecursiveChildUids.Add(addedUid);
    }

    [MustCallBase(true)]
    protected virtual void AddElementToHierarchy(Entity<THierarchyComp> hierarchyEntity, Entity<TElementComp> addedEntity)
    {
        if (hierarchyEntity.Comp.RecursiveChildUids.Contains(addedEntity))
        {
            //DebugTools.Assert($"Element entity {ToPrettyString(addedEntity.Owner)} already contained in hierarchy {ToPrettyString(hierarchyEntity.Owner)}!");
            Log.Error($"Element entity {ToPrettyString(addedEntity.Owner)} already contained in element {ToPrettyString(hierarchyEntity.Owner)}!");
            return;
        }

        InsertRecursiveChild(hierarchyEntity, addedEntity);

        var addedEv = new HierarchyElementAddedEvent<TElementComp>(addedEntity);
        RaiseLocalEvent(hierarchyEntity, ref addedEv);

        UpdateHierarchyEntityState(hierarchyEntity);
    }

    [MustCallBase(true)]
    protected virtual void RemoveElementFromHierarchy(Entity<THierarchyComp> hierarchyEntity, Entity<TElementComp> removedEntity)
    {
        hierarchyEntity.Comp.RecursiveChildUids.Remove(removedEntity);

        var removedEv = new HierarchyElementRemovedEvent<TElementComp>(removedEntity);
        RaiseLocalEvent(hierarchyEntity, ref removedEv);

        UpdateHierarchyEntityState(hierarchyEntity);
    }

    [MustCallBase(true)]
    protected virtual void AddDirectChild(Entity<TElementComp> elementEntity, EntityUid childUid)
    {
        if (elementEntity.Comp.ChildUids.Contains(childUid))
        {
            //DebugTools.Assert($"Element entity {ToPrettyString(childUid)} already contained in element {ToPrettyString(elementEntity.Owner)}!");
            Log.Error($"Element entity {ToPrettyString(childUid)} already contained in element {ToPrettyString(elementEntity.Owner)}!");
            return;
        }

        elementEntity.Comp.ChildUids.Add(childUid);
        UpdateElementEntityChildren(elementEntity);
    }

    [MustCallBase(true)]
    protected virtual void RemoveDirectChild(Entity<TElementComp> elementEntity, EntityUid childUid)
    {
        elementEntity.Comp.ChildUids.Remove(childUid);
        UpdateElementEntityChildren(elementEntity);
    }

    /// <summary>
    ///     Recursively sets new tree of the descendants of this.
    ///         Assumes the first thing this is called on is the first descendant, not the actual
    ///         parent of the descendants.
    /// </summary>
    protected virtual void RecursivelyUpdateDescendants(Entity<TElementComp> elementEntity, Entity<THierarchyComp>? newHierarchyEntity)
    {
        if (elementEntity.Comp.HierarchyUid is { } oldHierarchyUid)
            RemoveElementFromHierarchy((oldHierarchyUid, HierarchyQuery.GetComponent(oldHierarchyUid)), elementEntity);

        if (newHierarchyEntity is { })
            AddElementToHierarchy(newHierarchyEntity.Value, elementEntity);

        elementEntity.Comp.HierarchyUid = newHierarchyEntity;
        UpdateElementEntityHierarchy(elementEntity);

        foreach (var childUid in elementEntity.Comp.ChildUids)
            RecursivelyUpdateDescendants((childUid, ElementQuery.GetComponent(childUid)), newHierarchyEntity);
    }
}

/// <summary>
///     Raised on a hierarchy when an element was added in any part of it.
/// </summary>
[ByRefEvent]
public record struct HierarchyElementAddedEvent<TElementComp>(Entity<TElementComp> AddedEntity) where TElementComp : Component, IHierarchyElementComponent;

/// <summary>
///     Raised on a hierarchy when an element was removed from any part of it.
/// </summary>
[ByRefEvent]
public record struct HierarchyElementRemovedEvent<TElementComp>(Entity<TElementComp> RemovedEntity) where TElementComp : Component, IHierarchyElementComponent;
