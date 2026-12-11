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
    [Dependency] private EntityQuery<KsSalvageTabletCountedOreComponent> _countedQuery = default!;
    [Dependency] private EntityQuery<KsSalvageTabletOreBagComponent> _oreBagQuery = default!;
    [Dependency] private EntityQuery<KsSalvageTabletComponent> _tabletQuery = default!;
    [Dependency] private EntityQuery<StorageComponent> _storageQuery = default!;

    /// <summary>
    ///     How many units of the stack are spent: bagged once while a S.P.A.M. counted for the bag.
    /// </summary>
    public int GetCounted(Entity<StackComponent> stackEntity)
    {
        // Units that were used up took their count with them.
        return _countedQuery.TryComp(stackEntity.Owner, out var countedComponent)
            ? Math.Min(countedComponent.Counted, stackEntity.Comp.Count)
            : 0;
    }

    /// <summary>
    ///     Offers newly bagged units of ore to the tasks of the S.P.A.M.s counting for the bag: the one clipped to it, then
    ///         any carried by whoever holds the bag. They go to one account at most, the first whose tracked tasks want them.
    /// </summary>
    /// <returns>
    ///     Whether a logged-in S.P.A.M. counts for the bag, whether or not a task wanted the units. That is what spends
    ///         them: ore bagged with no S.P.A.M. counting (by a borg, by other crew) stays fresh.
    /// </returns>
    private bool Count(Entity<KsSalvageTabletOreBagComponent> bagEntity, StackComponent stackComponent, int amount)
    {
        if (amount <= 0)
            return false;

        var stackType = stackComponent.StackTypeId;
        Predicate<KsSalvageOreObjective> matches = objective => objective.Stack == stackType;

        var counted = false;
        EntityUid? clippedAccountUid = null;
        if (_itemSlotsSystem.GetItemOrNull(bagEntity.Owner, bagEntity.Comp.Slot) is { } clippedUid &&
            _tabletQuery.TryComp(clippedUid, out var clippedTabletComponent) &&
            _salvageTabletSystem.TryGetAccount((clippedUid, clippedTabletComponent), out var clippedAccountEntity))
        {
            counted = true;
            clippedAccountUid = clippedAccountEntity.Owner;
            if (_salvageTabletSystem.Advance(clippedAccountEntity.AsNullable(), matches, amount))
                return true;
        }

        if (!_salvageTabletSystem.TryGetHolder(bagEntity.Owner, out var holderUid))
            return counted;

        // Accounts, not tablets: only logged-in cards have one, each is offered the units once however many of its
        //      tablets the holder carries, and the tracked tasks are checked before any tablet's holder is worked out.
        var accountEnumerator = EntityQueryEnumerator<KsMinerAccountComponent>();
        while (accountEnumerator.MoveNext(out var accountUid, out var accountComponent))
        {
            if (accountUid == clippedAccountUid || accountComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            // Once something counts for the bag, an account that wants nothing has nothing left to decide.
            var wants = _salvageTabletSystem.Wants((accountUid, accountComponent), matches);
            if (!wants && counted ||
                !_salvageTabletSystem.IsCarriedBy((accountUid, accountComponent), holderUid))
                continue;

            counted = true;
            if (wants && _salvageTabletSystem.Advance((accountUid, accountComponent), matches, amount))
                return true;
        }

        return counted;
    }

    private bool IsInBagStorage(EntityUid uid, out Entity<KsSalvageTabletOreBagComponent> bagEntity)
    {
        bagEntity = default;
        if (!_containerSystem.TryGetContainingContainer(uid, out var container) ||
            !_oreBagQuery.TryComp(container.Owner, out var oreBagComponent) ||
            !_storageQuery.TryComp(container.Owner, out var storageComponent) ||
            storageComponent.Container != container)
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
        if (!_stackQuery.TryComp(args.Entity, out var stackComponent) ||
            !_storageQuery.TryComp(entity.Owner, out var storageComponent) ||
            storageComponent.Container != args.Container)
            return;

        var uncounted = stackComponent.Count - GetCounted((args.Entity, stackComponent));
        if (uncounted > 0 && Count(entity, stackComponent, uncounted))
            EnsureComp<KsSalvageTabletCountedOreComponent>(args.Entity).Counted = stackComponent.Count;
    }

    /// <summary>
    ///     Units moving from one stack to another: the counted ones stay counted, and the rest are counted now if they
    ///         are moving into a bag.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTransfer(Entity<StackComponent> entity, ref KsStackTransferEvent args)
    {
        if (!_stackQuery.TryComp(args.Donor, out var donorStackComponent))
            return;

        // Counted units move first, so a stack can never hand its uncounted ones over twice.
        var movedCounted = Math.Min(GetCounted((args.Donor, donorStackComponent)), args.Amount);
        if (_countedQuery.TryComp(args.Donor, out var donorCountedComponent))
            donorCountedComponent.Counted = Math.Min(donorCountedComponent.Counted, donorStackComponent.Count) - movedCounted;

        var movedUncounted = args.Amount - movedCounted;
        if (movedUncounted > 0 && IsInBagStorage(entity.Owner, out var bagEntity) && Count(bagEntity, entity.Comp, movedUncounted))
            movedCounted = args.Amount;

        if (movedCounted <= 0)
            return;

        // Clamped as it is read: the receiving stack may have lost counted units since.
        var recipientCounted = GetCounted(entity);
        EnsureComp<KsSalvageTabletCountedOreComponent>(entity.Owner).Counted = recipientCounted + movedCounted;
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
        var counted = Math.Min(entity.Comp.Counted, stackComponent.Count + newStackComponent.Count);
        var newCounted = Math.Min(counted, newStackComponent.Count);
        entity.Comp.Counted = counted - newCounted;
        if (newCounted > 0)
            EnsureComp<KsSalvageTabletCountedOreComponent>(args.NewId).Counted = newCounted;
    }
}
