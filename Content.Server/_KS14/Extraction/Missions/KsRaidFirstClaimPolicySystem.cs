using Content.Shared._KS14.Extraction.Missions;

namespace Content.Server._KS14.Extraction.Missions;

/// <summary>
///     <see cref="KsRaidMissionClaimPolicy.First"/>: the first to complete a mission claims it, then it is taken.
/// </summary>
public sealed partial class KsRaidFirstClaimPolicySystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnCanClaim(ref KsRaidCanClaimMissionEvent args)
    {
        // Combined with |=: Allowed starts false, and each policy system only grants for its own entries.
        if (args.Entry.Policy == KsRaidMissionClaimPolicy.First)
            args.Allowed |= !args.Entry.Claimed;
    }
}
