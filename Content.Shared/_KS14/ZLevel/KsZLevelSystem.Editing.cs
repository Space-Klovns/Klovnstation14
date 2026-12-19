namespace Content.Shared._KS14.ZLevel;

// Changes to a stack that keep its members and only rearrange them, for mapping tools. Joining a stack is
//      TryInsertIntoStack's, in Layering.
public sealed partial class KsZLevelSystem
{
    /// <summary>
    ///     Takes a z-level out of its stack, leaving it a stack of one, and the others as they were.
    /// </summary>
    /// <returns>Whether it left: false for a lone z-level, which has nothing to leave.</returns>
    public bool DetachFromStack(Entity<KsZLevelComponent?> entity)
    {
        if (!_zLevelQuery.Resolve(ref entity, logMissing: false))
            return false;

        var departedStack = entity.Comp!.AssociatedStack;
        if (departedStack.Count <= 1)
            return false;

        departedStack.Remove(entity.Comp.Node);

        var loneStack = new LinkedList<Entity<KsZLevelComponent>>();
        entity.Comp.AssociatedStack = loneStack;
        entity.Comp.Node = loneStack.AddFirst((entity.Owner, entity.Comp));

        DirtyStack(departedStack);
        Dirty(entity!);

        return true;
    }

    /// <summary>
    ///     Swaps a z-level with the one next to it in the stack.
    /// </summary>
    /// <param name="up">Swap with the one above when true, the one below when false.</param>
    /// <returns>Whether it moved: false at the end of the stack.</returns>
    public bool TryMoveInStack(Entity<KsZLevelComponent?> entity, bool up)
    {
        if (!_zLevelQuery.Resolve(ref entity, logMissing: false))
            return false;

        var node = entity.Comp!.Node;
        var neighbourNode = up ? node.Next : node.Previous;
        if (neighbourNode == null)
            return false;

        // The same node goes back in, so the Node every member holds stays the one that is in the list.
        var stack = entity.Comp.AssociatedStack;
        stack.Remove(node);
        if (up)
            stack.AddAfter(neighbourNode, node);
        else
            stack.AddBefore(neighbourNode, node);

        DirtyStack(stack);
        return true;
    }

    /// <summary>
    ///     Every z-level replicates the whole stack, so a change to it leaves every member with a stale state.
    /// </summary>
    private void DirtyStack(LinkedList<Entity<KsZLevelComponent>> stack)
    {
        foreach (var memberEntity in stack)
            Dirty(memberEntity);
    }
}
