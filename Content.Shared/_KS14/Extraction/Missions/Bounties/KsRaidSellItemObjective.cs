using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions.Bounties;

/// <summary>
///     "Sell one of these": a bounty on an entity prototype, matched exactly, for loot stamped in one raid. Loot from an
///         earlier raid doesn't count, so a stash in the hub can't claim a bounty the moment it is posted.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidSellItemObjective : KsRaidMissionObjective
{
    [DataField(required: true)]
    public EntProtoId Item;

    /// <summary>
    ///     The raid whose loot counts: the loot stamp's <c>RaidStamp</c>.
    /// </summary>
    [DataField]
    public int RaidStamp;

    /// <summary>
    ///     How the board says it: takes <c>$subject</c>.
    /// </summary>
    [DataField]
    public LocId Text = "ks-extraction-mission-sell-item";

    public override KsRaidMissionDisplay Describe()
    {
        return new KsRaidMissionDisplay(Text, Item);
    }
}
