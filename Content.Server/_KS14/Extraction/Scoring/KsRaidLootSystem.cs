using Content.Server._KS14.Extraction.Events;
using Content.Server.Cargo.Systems;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.Stacks;
using Content.Shared.Item;
using Content.Shared.Stacks;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Stamps what lies on a raid map when the raid starts as loot, with its price then, and keeps the stamp true as
///         stacks split and merge. Items that appear later (debris, gibs, a mob's drops from its own body) are not loot.
/// </summary>
public sealed partial class KsRaidLootSystem : KsSharedRaidLootSystem
{
    [Dependency] private PricingSystem _pricingSystem = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        var itemUids = new List<EntityUid>();
        CollectUnstampedItems(args.RaidMapUid, itemUids);

        foreach (var itemUid in itemUids)
        {
            var count = GetCount(itemUid);
            AddComp(itemUid, new KsRaidLootComponent
            {
                LootUnits = count,
                UnitPrice = _pricingSystem.GetPrice(itemUid, includeContents: false) / Math.Max(count, 1),
                RaidStamp = args.RaidStamp,
            });
        }
    }

    /// <summary>
    ///     Every item on the map not yet stamped, contents included (a held or contained entity is its holder's
    ///         transform child). The tree walk reaches paused entities too, as an item paused on its own still lies on the
    ///         raid map.
    /// </summary>
    private void CollectUnstampedItems(EntityUid mapUid, List<EntityUid> itemUids)
    {
        var pending = new Stack<EntityUid>();
        pending.Push(mapUid);
        while (pending.TryPop(out var parentUid))
        {
            var childEnumerator = EntityManager.TransformQuery.GetComponent(parentUid).ChildEnumerator;
            while (childEnumerator.MoveNext(out var childUid))
            {
                if (_itemQuery.HasComp(childUid) && !_lootQuery.HasComp(childUid))
                    itemUids.Add(childUid);

                pending.Push(childUid);
            }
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
            newLootComponent.UnitPrice = original.Comp.UnitPrice;
            newLootComponent.RaidStamp = original.Comp.RaidStamp;
            Dirty(args.NewId, newLootComponent);
        }

        original.Comp.LootUnits = lootTotal - newLoot;
        original.Comp.ScoredUnits = scoredTotal - newScored;
        Dirty(original);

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
            Dirty(recipient.Owner, recipientLoot);
        }

        var movedLoot = Math.Min(GetLoot(args.Donor), args.Amount);
        if (movedLoot <= 0)
            return;

        var movedScored = Math.Min(GetScored(args.Donor), movedLoot);

        var donorLoot = _lootQuery.Comp(args.Donor);
        donorLoot.LootUnits = GetLoot(args.Donor) - movedLoot;
        donorLoot.ScoredUnits = GetScored(args.Donor) - movedScored;
        Dirty(args.Donor, donorLoot);

        recipientLoot ??= EnsureComp<KsRaidLootComponent>(recipient.Owner);
        // A stack of one kind has one price; a recipient with no loot left takes the donor's.
        if (recipientLootUnits <= 0)
        {
            recipientLoot.UnitPrice = donorLoot.UnitPrice;
            recipientLoot.RaidStamp = donorLoot.RaidStamp;
        }

        recipientLoot.LootUnits = recipientLootUnits + movedLoot;
        recipientLoot.ScoredUnits = recipientScoredUnits + movedScored;
        Dirty(recipient.Owner, recipientLoot);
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
        Dirty(uid, lootComponent);
        return unscored;
    }
}
