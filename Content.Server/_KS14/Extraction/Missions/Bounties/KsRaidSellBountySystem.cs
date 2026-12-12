using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions.Bounties;
using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Server._KS14.Extraction.Missions.Bounties;

/// <summary>
///     Claims the sell-item missions a sale completed, once it is paid: the first contractor to sell a wanted item
///         takes the bounty, and it is crossed off for everyone.
/// </summary>
public sealed partial class KsRaidSellBountySystem : SharedKsRaidSellBountySystem
{
    [Dependency] private KsRaidMissionSystem _missionSystem = default!;

    [SubscribeLocalEvent]
    private void OnSold(Entity<KsRaidMissionBoardComponent> board, ref KsRaidSoldEvent args)
    {
        if (!_missionSystem.TryGetLedger(out var ledger))
            return;

        var completed = new List<(int Index, KsRaidMissionEntry Entry, KsRaidSoldItem Item)>();
        FindCompleted(board, args.Items, completed);

        foreach (var (index, _, _) in completed)
        {
            _missionSystem.TryClaim(ledger, index, args.Seller);
        }
    }
}
