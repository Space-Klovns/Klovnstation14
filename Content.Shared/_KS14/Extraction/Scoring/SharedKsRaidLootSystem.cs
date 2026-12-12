using Content.Shared._KS14.Stacks;
using Content.Shared.Stacks;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     Reads and spends loot stamps, on both sides, so a sale is predicted. Stamping and keeping the stamp true as
///         stacks split and merge is the server's (<c>KsRaidLootSystem</c>).
/// </summary>
public abstract partial class SharedKsRaidLootSystem : EntitySystem
{
    [Dependency] protected EntityQuery<KsRaidLootComponent> _lootQuery = default!;
    [Dependency] protected EntityQuery<StackComponent> _stackQuery = default!;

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
    ///     What one unit of the entity was worth when it was stamped, without what it holds. Zero if it isn't loot.
    /// </summary>
    public double GetUnitPrice(EntityUid uid)
    {
        return _lootQuery.TryComp(uid, out var lootComponent) ? lootComponent.UnitPrice : 0d;
    }

    /// <summary>
    ///     The raid the entity was stamped in. Zero if it isn't loot.
    /// </summary>
    public int GetRaidIndex(EntityUid uid)
    {
        return _lootQuery.TryComp(uid, out var lootComponent) ? lootComponent.RaidIndex : 0;
    }

    /// <summary>
    ///     A stack holds one stamp, so loot of different raids does not merge: it would put one raid's units under
    ///         another's index, and a bounty of one raid would pay for the other's.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCanMergeStacks(Entity<KsRaidLootComponent> recipient, ref KsCanMergeStacksEvent args)
    {
        if (GetLoot(recipient.Owner) > 0 && GetLoot(args.Donor) > 0 && GetRaidIndex(args.Donor) != recipient.Comp.RaidIndex)
            args.Cancelled = true;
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
        Dirty(uid, lootComponent);
    }

    protected int GetCount(EntityUid uid)
    {
        return _stackQuery.TryComp(uid, out var stackComponent) ? stackComponent.Count : 1;
    }
}
