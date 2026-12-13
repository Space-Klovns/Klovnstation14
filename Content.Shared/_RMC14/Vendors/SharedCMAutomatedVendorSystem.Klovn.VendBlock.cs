using Content.Shared._KS14.Vendors;

namespace Content.Shared._RMC14.Vendors;

/// <summary>
///     The one rule for whether a vendor entry can be taken and what a section still asks, which the stock and tgui
///         vendor windows both show. The server's own vend check (<see cref="OnVendBui"/>) stays upstream's: it claims
///         as it checks (a take-all, a choice) and logs each refusal, so it is not rewritten in terms of this.
/// </summary>
public abstract partial class SharedCMAutomatedVendorSystem
{
    /// <summary>
    ///     Why <paramref name="userUid"/> can't take <paramref name="entry"/> of <paramref name="section"/> now, the
    ///         first that applies, or <see cref="KsVendorEntryBlockReason.None"/> if they can.
    /// </summary>
    public KsVendorEntryBlockReason KsGetEntryBlockReason(
        CMAutomatedVendorComponent vendor,
        CMVendorSection section,
        CMVendorEntry entry,
        EntityUid? userUid)
    {
        var vendorUser = userUid is { } uid ? CompOrNull<CMVendorUserComponent>(uid) : null;
        if (!KsMeetsEntryRequirements(userUid, entry))
            return KsVendorEntryBlockReason.MissingPerk;

        if (section.Choices is { } choices &&
            (vendorUser == null ? choices.Amount <= 0 : vendorUser.Choices.GetValueOrDefault(choices.Id) >= choices.Amount))
        {
            return KsVendorEntryBlockReason.ChoicesUsedUp;
        }

        if (entry.Amount <= 0)
            return KsVendorEntryBlockReason.OutOfStock;

        if (section.TakeAll is { } takeAllId && vendorUser != null && vendorUser.TakeAll.Contains((takeAllId, entry.Id)))
            return KsVendorEntryBlockReason.Taken;

        if (section.TakeOne is { } takeOneId && vendorUser != null && vendorUser.TakeOne.Contains(takeOneId))
            return KsVendorEntryBlockReason.Taken;

        if (entry.Points is { } price && (vendorUser == null || KsGetUserPoints(vendor, vendorUser) < price))
            return KsVendorEntryBlockReason.CannotAfford;

        return KsVendorEntryBlockReason.None;
    }

    /// <summary>
    ///     What <paramref name="section"/> still asks of the player owning <paramref name="vendorUser"/> (null for one
    ///         who has never vended), and for <see cref="KsVendorSectionStatus.Choose"/> how many choices are left.
    /// </summary>
    public KsVendorSectionStatus KsGetSectionStatus(CMVendorSection section, CMVendorUserComponent? vendorUser, out int choicesLeft)
    {
        choicesLeft = 0;
        if (section.TakeAll is { } takeAllId)
        {
            foreach (var entry in section.Entries)
            {
                if (vendorUser == null || !vendorUser.TakeAll.Contains((takeAllId, entry.Id)))
                    return KsVendorSectionStatus.TakeAll;
            }

            return KsVendorSectionStatus.None;
        }

        if (section.TakeOne is { } takeOneId)
        {
            return vendorUser == null || !vendorUser.TakeOne.Contains(takeOneId)
                ? KsVendorSectionStatus.TakeOne
                : KsVendorSectionStatus.None;
        }

        if (section.Choices is not { } choices)
            return KsVendorSectionStatus.None;

        // One who has never vended is told the whole amount, even none.
        choicesLeft = vendorUser == null ? choices.Amount : choices.Amount - vendorUser.Choices.GetValueOrDefault(choices.Id);
        return vendorUser == null || choicesLeft > 0 ? KsVendorSectionStatus.Choose : KsVendorSectionStatus.None;
    }

    /// <summary>
    ///     The player's points that <paramref name="vendor"/> spends: its points type, or their ordinary points.
    /// </summary>
    public int KsGetUserPoints(CMAutomatedVendorComponent vendor, CMVendorUserComponent? vendorUser)
    {
        return vendor.PointsType == null
            ? vendorUser?.Points ?? 0
            : vendorUser?.ExtraPoints?.GetValueOrDefault(vendor.PointsType) ?? 0;
    }
}
