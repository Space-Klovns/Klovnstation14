using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions.Bounties;

namespace Content.Server._KS14.Extraction.Missions.Bounties;

/// <summary>
///     Claims the sell-item missions a sale completed, once it is paid: the first contractor to sell a wanted item
///         takes the bounty, and it is crossed off for everyone.
/// </summary>
public sealed partial class KsRaidSellBountySystem : SharedKsRaidSellBountySystem
{
    [Dependency] private KsRaidMissionSystem _missionSystem = default!;

    protected override void ClaimCompleted(Entity<KsRaidMissionBoardComponent> board, int index, EntityUid sellerUid)
    {
        if (_missionSystem.TryGetLedger(out var ledger))
            _missionSystem.TryClaim(ledger, index, sellerUid);
    }
}
