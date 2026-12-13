using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Shared._KS14.Extraction.Missions.Bounties;

/// <summary>
///     The sell-item kind of mission, on the sell hatch: what a sale earns beyond its prices. Shared, so a client
///         predicts the bonus and the popup the server's sale pays. The server's override claims the missions the sale
///         completed.
/// </summary>
public abstract partial class KsSharedRaidSellBountySystem : EntitySystem
{
    [Dependency] private KsSharedRaidMissionSystem _missionSystem = default!;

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
                if (item.Prototype != objective.Item || item.RaidStamp != objective.RaidStamp)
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
    ///     The client's prediction of a claim: remembered so a second predicted sale does not show a bonus the server
    ///         will not pay, and forgotten on every state the client applies (<see cref="ForgetPendingClaims"/>). The
    ///         server claims for real.
    /// </summary>
    protected virtual void ClaimCompleted(Entity<KsRaidMissionBoardComponent> board, int index, EntityUid sellerUid)
    {
        board.Comp.PendingClaims.Add(index);
    }

    /// <summary>
    ///     Drops the claims this client's predicted sales made. A predicted sale is run again on every state the client
    ///         applies until the server has handled it (the engine re-raises its message for each re-predicted tick), so
    ///         its claim is made again then; one the server handled is in the board's state. A claim kept across a
    ///         state would make the re-run find its own first run's claim and predict no bonus.
    /// </summary>
    protected void ForgetPendingClaims(Entity<KsRaidMissionBoardComponent> board)
    {
        board.Comp.PendingClaims.Clear();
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
