using Content.Shared._KS14.SalvageTablet;
using Content.Shared._KS14.Stacks;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Robust.Shared.Containers;

namespace Content.Server._KS14.SalvageTablet;

/// <summary>
///     Counts ore that enters an ore bag toward the ore tasks of a logged-in S.P.A.M.: the one clipped to the bag, or
///         any carried by whoever holds the bag.
///
///     Ore reaches a bag two ways: as its own entity, or as units merged into a stack already inside. Both are counted
///         here, and each unit only the first time it goes into a bag a S.P.A.M. counts for, whether a task wanted it then
///         or not: a stack remembers how many of its units are spent.
/// </summary>
public sealed partial class KsSalvageTabletOreSystem : EntitySystem
{
    [Dependency] private KsSalvageTabletSystem _salvageTabletSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private EntityQuery<StackComponent> _stackQuery = default!;
    [Dependency] private EntityQuery<KsSalvageTabletCountedOreComponent> _spentQuery = default!;
    [Dependency] private EntityQuery<KsSalvageTabletOreBagComponent> _oreBagQuery = default!;
    [Dependency] private EntityQuery<KsSalvageTabletComponent> _tabletQuery = default!;
    [Dependency] private EntityQuery<StorageComponent> _storageQuery = default!;

    /// <summary>
    ///     How many units of the stack are spent: bagged once while a S.P.A.M. counted for the bag.
    /// </summary>
    public int GetSpent(Entity<StackComponent> stackEntity)
    {
        // Units that were used up took their mark with them.
        return _spentQuery.TryComp(stackEntity.Owner, out var spentComponent)
            ? Math.Min(spentComponent.Spent, stackEntity.Comp.Count)
            : 0;
    }

    /// <summary>
    ///     The only writer of the mark: clamped to what the stack can hold, and gone when nothing is spent, so a stack
    ///         never keeps an empty component.
    /// </summary>
    /// <param name="capacity">How many units the stack holds, or is about to hold.</param>
    private void SetSpent(Entity<StackComponent> stackEntity, int spent, int capacity)
    {
        spent = Math.Clamp(spent, 0, capacity);
        if (spent == 0)
            RemComp<KsSalvageTabletCountedOreComponent>(stackEntity.Owner);
        else
            EnsureComp<KsSalvageTabletCountedOreComponent>(stackEntity.Owner).Spent = spent;
    }

    /// <summary>
    ///     Offers newly bagged units of ore to the tasks of the S.P.A.M.s counting for the bag: the one clipped to it, then
    ///         any carried by whoever holds the bag. They go to one account at most, the first whose tracked tasks want them.
    /// </summary>
    /// <returns>
    ///     Whether the units are now spent: a logged-in S.P.A.M. counts for the bag, whether or not a task wanted the
    ///         units. Ore bagged with no S.P.A.M. counting (by a borg, by other crew) stays fresh.
    /// </returns>
    private bool TrySpend(Entity<KsSalvageTabletOreBagComponent> bagEntity, StackComponent stackComponent, int amount)
    {
        var stackType = stackComponent.StackTypeId;
        Predicate<KsSalvageOreObjective> matches = objective => objective.Stack == stackType;

        var hasClippedAccount = TryGetClippedAccount(bagEntity, out var clippedAccountEntity);
        EntityUid? bagHolderUid = _salvageTabletSystem.TryGetHolder(bagEntity.Owner, out var holderUid) ? holderUid : null;

        var bagCounted = false;

        // One account is offered the units once, however many of its tablets count for the bag.
        bool Offer(Entity<KsMinerAccountComponent> accountEntity)
        {
            // Once something counts for the bag, an account that wants nothing has nothing left to decide.
            var wants = _salvageTabletSystem.Wants(accountEntity, matches);
            if (!wants && bagCounted || !_salvageTabletSystem.CountsFor(accountEntity, bagEntity, bagHolderUid))
                return false;

            bagCounted = true;
            return wants && _salvageTabletSystem.Advance(accountEntity.AsNullable(), matches, amount);
        }

        // The clipped tablet's account goes first, so the bag's own tablet wins over one its holder carries.
        if (hasClippedAccount && Offer(clippedAccountEntity))
            return true;

        var accountEnumerator = EntityQueryEnumerator<KsMinerAccountComponent>();
        while (accountEnumerator.MoveNext(out var accountUid, out var accountComponent))
        {
            if (hasClippedAccount && accountUid == clippedAccountEntity.Owner || accountComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            if (Offer((accountUid, accountComponent)))
                return true;
        }

        return bagCounted;
    }

    private bool TryGetClippedAccount(Entity<KsSalvageTabletOreBagComponent> bagEntity, out Entity<KsMinerAccountComponent> accountEntity)
    {
        accountEntity = default;
        return _itemSlotsSystem.GetItemOrNull(bagEntity.Owner, bagEntity.Comp.Slot) is { } clippedUid &&
               _tabletQuery.TryComp(clippedUid, out var clippedTabletComponent) &&
               _salvageTabletSystem.TryGetAccount((clippedUid, clippedTabletComponent), out accountEntity);
    }

    private bool IsBagStorage(EntityUid bagUid, BaseContainer container)
    {
        return _storageQuery.TryComp(bagUid, out var storageComponent) && storageComponent.Container == container;
    }

    private bool IsInBagStorage(EntityUid uid, out Entity<KsSalvageTabletOreBagComponent> bagEntity)
    {
        bagEntity = default;
        if (!_containerSystem.TryGetContainingContainer(uid, out var container) ||
            !_oreBagQuery.TryComp(container.Owner, out var oreBagComponent) ||
            !IsBagStorage(container.Owner, container))
            return false;

        bagEntity = (container.Owner, oreBagComponent);
        return true;
    }

    /// <summary>
    ///     Ore put in the bag as its own entity.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnInserted(Entity<KsSalvageTabletOreBagComponent> entity, ref EntInsertedIntoContainerMessage args)
    {
        if (!_stackQuery.TryComp(args.Entity, out var stackComponent) || !IsBagStorage(entity.Owner, args.Container))
            return;

        var fresh = stackComponent.Count - GetSpent((args.Entity, stackComponent));
        if (fresh > 0 && TrySpend(entity, stackComponent, fresh))
            SetSpent((args.Entity, stackComponent), stackComponent.Count, stackComponent.Count);
    }

    /// <summary>
    ///     Units moving from one stack to another: the spent ones stay spent, and the rest are spent now if they are
    ///         moving into a bag.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTransfer(Entity<StackComponent> entity, ref KsStackTransferEvent args)
    {
        if (!_stackQuery.TryComp(args.Donor, out var donorStackComponent))
            return;

        // Spent units move first, so a stack can never hand its fresh ones over twice. The event comes before either
        //      count changes, so the donor is clamped to the count it still has and the recipient to the one it will have.
        var donorEntity = (args.Donor, donorStackComponent);
        var movedSpent = Math.Min(GetSpent(donorEntity), args.Amount);
        SetSpent(donorEntity, GetSpent(donorEntity) - movedSpent, donorStackComponent.Count);

        var movedFresh = args.Amount - movedSpent;
        if (movedFresh > 0 && IsInBagStorage(entity.Owner, out var bagEntity) && TrySpend(bagEntity, entity.Comp, movedFresh))
            movedSpent = args.Amount;

        if (movedSpent <= 0)
            return;

        SetSpent(entity, GetSpent(entity) + movedSpent, entity.Comp.Count + args.Amount);
    }

    /// <summary>
    ///     A split leaves no way to tell which units went where, and units are alike, so the spent ones are shared out:
    ///         the new stack takes as many as it can hold and the rest stay. Neither half may claim more than were spent.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSplit(Entity<KsSalvageTabletCountedOreComponent> entity, ref StackSplitEvent args)
    {
        if (!_stackQuery.TryComp(entity.Owner, out var stackComponent) ||
            !_stackQuery.TryComp(args.NewId, out var newStackComponent))
            return;

        // The units have left this stack already, so it held them both before.
        var spent = Math.Min(entity.Comp.Spent, stackComponent.Count + newStackComponent.Count);
        var newSpent = Math.Min(spent, newStackComponent.Count);
        SetSpent((entity.Owner, stackComponent), spent - newSpent, stackComponent.Count);
        SetSpent((args.NewId, newStackComponent), newSpent, newStackComponent.Count);
    }
}
