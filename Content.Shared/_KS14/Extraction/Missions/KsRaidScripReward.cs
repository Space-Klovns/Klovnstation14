using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     Flat scrip, paid when the mission is claimed. A framework seam with no live user yet (§C.162): only tests post it.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidScripReward : KsRaidMissionReward
{
    [DataField(required: true)]
    public int Amount;

    /// <summary>
    ///     How the board says it: takes <c>$amount</c>.
    /// </summary>
    [DataField]
    public LocId Text = "ks-extraction-reward-scrip";

    public override KsRaidMissionRewardDisplay Describe()
    {
        return new KsRaidMissionRewardDisplay(Text, (float) Amount);
    }

    public override int GetScripOnClaim(in KsRaidMissionContext context)
    {
        return Amount;
    }
}
