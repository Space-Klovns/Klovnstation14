using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Missions;

/// <summary>
///     What a mission pays. Pure data and arithmetic, shared, so a client predicts what the server pays.
/// </summary>
[ImplicitDataDefinitionForInheritors, Serializable, NetSerializable]
public abstract partial class KsRaidMissionReward
{
    /// <summary>
    ///     The colour what this pays is shown in (a board's line, a sell window's suffix) in place of the usual one,
    ///         for a reward that should stand out; null: the usual.
    /// </summary>
    [DataField]
    public Color? Highlight;

    /// <summary>
    ///     How a board says what this pays: a locale string that takes <c>$amount</c>.
    /// </summary>
    public abstract KsRaidMissionRewardDisplay Describe();

    /// <summary>
    ///     Extra value, in price units before the sell rate, that completing the mission adds to a sale.
    /// </summary>
    public virtual double GetBonusValue(in KsRaidMissionContext context)
    {
        return 0d;
    }

    /// <summary>
    ///     Scrip paid straight to the claimant when the mission is claimed, apart from any sale.
    /// </summary>
    public virtual int GetScripOnClaim(in KsRaidMissionContext context)
    {
        return 0;
    }
}

/// <summary>
///     What a reward may depend on: who completes the mission (a framework seam, §C.162: no reward reads
///         <paramref name="Seller"/> yet), and the value of the thing handed in (a sold unit's
///         unit price; zero where there is none).
/// </summary>
public readonly record struct KsRaidMissionContext(EntityUid Seller, double SubjectValue = 0d);

[Serializable, NetSerializable]
public readonly record struct KsRaidMissionRewardDisplay(LocId Text, float Amount);
