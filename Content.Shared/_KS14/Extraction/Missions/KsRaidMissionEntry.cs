using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     One posted mission. The server's ledger owns the entries; boards hold copies (<see cref="Copy"/>), so a copy
///         is never changed behind the ledger's back.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsRaidMissionEntry(KsRaidMissionObjective objective, KsRaidMissionReward reward, KsRaidMissionClaimPolicy policy = KsRaidMissionClaimPolicy.First)
{
    public readonly KsRaidMissionObjective Objective = objective;
    public readonly KsRaidMissionReward Reward = reward;
    public readonly KsRaidMissionClaimPolicy Policy = policy;
    public bool Claimed;
    public string? ClaimedByName;

    /// <summary>
    ///     Objective and reward are shared, as they are never changed after posting.
    /// </summary>
    public KsRaidMissionEntry Copy()
    {
        return new KsRaidMissionEntry(Objective, Reward, Policy) { Claimed = Claimed, ClaimedByName = ClaimedByName };
    }
}
