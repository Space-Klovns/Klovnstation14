using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     A sale pays <see cref="Multiple"/> times the price of the unit that completes the mission: the bonus is the
///         difference, one unit's price at 2x.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidSalePriceMultipleReward : KsRaidMissionReward
{
    [DataField]
    public float Multiple = 2f;

    /// <summary>
    ///     How the board says it: takes <c>$amount</c>.
    /// </summary>
    [DataField]
    public LocId Text = "ks-extraction-reward-sale-multiple";

    public override KsRaidMissionRewardDisplay Describe()
    {
        return new KsRaidMissionRewardDisplay(Text, Multiple);
    }

    public override double GetBonusValue(in KsRaidMissionContext context)
    {
        return (Multiple - 1d) * context.SubjectValue;
    }
}
