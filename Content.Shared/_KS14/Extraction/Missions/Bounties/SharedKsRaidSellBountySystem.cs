using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Shared._KS14.Extraction.Missions.Bounties;

/// <summary>
///     The sell-item kind of mission, on the sell hatch: what a sale earns beyond its prices. Shared, so a client
///         predicts the bonus and the popup the server's sale pays. The server's override claims the missions the sale
///         completed.
/// </summary>
public abstract partial class SharedKsRaidSellBountySystem : EntitySystem
{
    [Dependency] private SharedKsRaidMissionSystem _missionSystem = default!;

    /// <summary>
    ///     The open sell-item missions the items complete, with the item that completes each: at most one item per
    ///         mission, and a unit of loot serves at most one mission.
    /// </summary>
    public void FindCompleted(Entity<KsRaidMissionBoardComponent> board, IReadOnlyList<KsRaidSoldItem> items, List<(int Index, KsRaidMissionEntry Entry, KsRaidSoldItem Item)> output)
    {
        var open = new List<(int Index, KsRaidMissionEntry Entry)>();
        _missionSystem.GetOpen(board, static entry => entry.Objective is KsRaidSellItemObjective, open);
        open.RemoveAll(mission => board.Comp.PendingClaims.Contains(mission.Index));

        var unitsLeft = new Dictionary<EntityUid, int>();
        foreach (var (index, entry) in open)
        {
            var objective = (KsRaidSellItemObjective) entry.Objective;
            foreach (var item in items)
            {
                if (item.Prototype != objective.Item || item.RaidIndex != objective.RaidIndex)
                    continue;

                var left = unitsLeft.GetValueOrDefault(item.Uid, item.Units);
                if (left <= 0)
                    continue;

                unitsLeft[item.Uid] = left - 1;
                output.Add((index, entry, item));
                break;
            }
        }
    }

    /// <summary>
    ///     A sale was paid: the missions it completed are claimed. What claiming means is the side's own.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSold(Entity<KsRaidMissionBoardComponent> board, ref KsRaidSoldEvent args)
    {
        var completed = new List<(int Index, KsRaidMissionEntry Entry, KsRaidSoldItem Item)>();
        FindCompleted(board, args.Items, completed);

        foreach (var (index, _, _) in completed)
        {
            ClaimCompleted(board, index, args.Seller);
        }
    }

    /// <summary>
    ///     The client's prediction of a claim: remembered until the board's state says what the server did, so a second
    ///         predicted sale does not show a bonus the server will not pay. The server claims for real.
    /// </summary>
    protected virtual void ClaimCompleted(Entity<KsRaidMissionBoardComponent> board, int index, EntityUid sellerUid)
    {
        board.Comp.PendingClaims.Add(index);
    }

    [SubscribeLocalEvent]
    private void OnGetSaleBonus(Entity<KsRaidMissionBoardComponent> board, ref KsRaidGetSaleBonusEvent args)
    {
        var completed = new List<(int Index, KsRaidMissionEntry Entry, KsRaidSoldItem Item)>();
        FindCompleted(board, args.Items, completed);

        foreach (var (_, entry, item) in completed)
        {
            args.BonusValue += entry.Reward.GetBonusValue(new KsRaidMissionContext(args.Seller, item.UnitPrice));
            args.BonusColor ??= entry.Reward.Highlight;
        }
    }
}
