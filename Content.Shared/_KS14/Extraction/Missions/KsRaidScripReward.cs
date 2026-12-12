using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     Flat scrip, paid when the mission is claimed.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidScripReward : KsRaidMissionReward
{
    [DataField(required: true)]
    public int Amount;

    public override KsRaidMissionRewardDisplay Describe()
    {
        return new KsRaidMissionRewardDisplay("ks-extraction-reward-scrip", Amount);
    }

    public override int GetScripOnClaim(in KsRaidMissionContext context)
    {
        return Amount;
    }
}
