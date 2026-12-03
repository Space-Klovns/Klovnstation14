using Content.Server._KS14.Extraction.Events;
using Content.Server.Cargo.Systems;
using Content.Shared._KS14.Stacks;
using Content.Shared.Item;
using Content.Shared.Stacks;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Stamps what lies on a raid map when the raid starts as loot, and keeps the stamp true as stacks split and merge.
///         Items that appear later (debris, gibs, a mob's drops from its own body) are not loot.
/// </summary>
public sealed partial class KsRaidLootSystem : EntitySystem
{
    [Dependency] private PricingSystem _pricingSystem = default!;
    [Dependency] private EntityQuery<KsRaidLootComponent> _lootQuery = default!;
    [Dependency] private EntityQuery<StackComponent> _stackQuery = default!;

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        var itemUids = new List<EntityUid>();
        var query = AllEntityQuery<ItemComponent, TransformComponent>();
        while (query.MoveNext(out var itemUid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == args.RaidMapUid && !_lootQuery.HasComp(itemUid))
                itemUids.Add(itemUid);
        }

        foreach (var itemUid in itemUids)
        {
            AddComp(itemUid, new KsRaidLootComponent { LootUnits = GetCount(itemUid) });
        }
    }

    /// <summary>
    ///     The original's count is already reduced when this is raised, so the loot it had is read against both counts.
    ///         Loot moves to the new stack first.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnStackSplit(Entity<KsRaidLootComponent> original, ref StackSplitEvent args)
    {
        var newCount = GetCount(args.NewId);
        var total = GetCount(original.Owner) + newCount;

        var lootTotal = Math.Min(original.Comp.LootUnits, total);
        var scoredTotal = Math.Min(original.Comp.ScoredUnits, lootTotal);
        var newLoot = Math.Min(lootTotal, newCount);
        var newScored = Math.Min(scoredTotal, newLoot);

        if (newLoot > 0)
        {
            var newLootComponent = EnsureComp<KsRaidLootComponent>(args.NewId);
            newLootComponent.LootUnits = newLoot;
            newLootComponent.ScoredUnits = newScored;
        }

        original.Comp.LootUnits = lootTotal - newLoot;
        original.Comp.ScoredUnits = scoredTotal - newScored;

        if (original.Comp.LootUnits <= 0)
            RemCompDeferred<KsRaidLootComponent>(original.Owner);
    }

    /// <summary>
    ///     Units that move between stacks take their stamp along, loot first. Units without a stamp that merge into a
    ///         loot stack stay without one, so merging launders nothing. Raised on the recipient only, and the recipient of
    ///         a stack that holds loot is an item, so this subscribes to the item.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnStackTransfer(Entity<ItemComponent> recipient, ref KsStackTransferEvent args)
    {
        // Read before the transfer, and written back: units the recipient used up earlier must not come back as loot
        // when its count grows again.
        var recipientLootUnits = GetLoot(recipient.Owner);
        var recipientScoredUnits = GetScored(recipient.Owner);
        if (_lootQuery.TryComp(recipient.Owner, out var recipientLoot))
        {
            recipientLoot.LootUnits = recipientLootUnits;
            recipientLoot.ScoredUnits = recipientScoredUnits;
        }

        var movedLoot = Math.Min(GetLoot(args.Donor), args.Amount);
        if (movedLoot <= 0)
            return;

        var movedScored = Math.Min(GetScored(args.Donor), movedLoot);

        var donorLoot = _lootQuery.Comp(args.Donor);
        donorLoot.LootUnits = GetLoot(args.Donor) - movedLoot;
        donorLoot.ScoredUnits = GetScored(args.Donor) - movedScored;

        recipientLoot ??= EnsureComp<KsRaidLootComponent>(recipient.Owner);
        recipientLoot.LootUnits = recipientLootUnits + movedLoot;
        recipientLoot.ScoredUnits = recipientScoredUnits + movedScored;
    }

    /// <summary>
    ///     Loot units of the entity, never more than it has.
    /// </summary>
    public int GetLoot(EntityUid uid)
    {
        return _lootQuery.TryComp(uid, out var lootComponent)
            ? Math.Max(Math.Min(lootComponent.LootUnits, GetCount(uid)), 0)
            : 0;
    }

    /// <summary>
    ///     Loot units that were scored already.
    /// </summary>
    public int GetScored(EntityUid uid)
    {
        return _lootQuery.TryComp(uid, out var lootComponent)
            ? Math.Max(Math.Min(lootComponent.ScoredUnits, GetLoot(uid)), 0)
            : 0;
    }

    /// <summary>
    ///     Marks every loot unit scored and returns how many were not yet.
    /// </summary>
    public int TakeUnscored(EntityUid uid)
    {
        if (!_lootQuery.TryComp(uid, out var lootComponent))
            return 0;

        var unscored = GetLoot(uid) - GetScored(uid);
        lootComponent.ScoredUnits = lootComponent.LootUnits;
        return unscored;
    }

    /// <summary>
    ///     Takes units out of the loot, as when part of a stack is sold.
    /// </summary>
    public void RemoveLootUnits(EntityUid uid, int units)
    {
        if (!_lootQuery.TryComp(uid, out var lootComponent))
            return;

        lootComponent.LootUnits = Math.Max(GetLoot(uid) - units, 0);
        lootComponent.ScoredUnits = Math.Min(lootComponent.ScoredUnits, lootComponent.LootUnits);
    }

    /// <summary>
    ///     What one unit of the entity is worth, without what it holds.
    /// </summary>
    public double GetUnitPrice(EntityUid uid)
    {
        return _pricingSystem.GetPrice(uid, includeContents: false) / Math.Max(GetCount(uid), 1);
    }

    private int GetCount(EntityUid uid)
    {
        return _stackQuery.TryComp(uid, out var stackComponent) ? stackComponent.Count : 1;
    }
}
