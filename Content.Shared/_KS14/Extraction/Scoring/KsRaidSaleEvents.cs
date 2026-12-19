using Robust.Shared.Prototypes;
namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     One thing in a sale, read when the sale was worked out: <paramref name="Units"/> loot units of the entity,
///         each worth <paramref name="UnitPrice"/>, stamped in raid <paramref name="RaidStamp"/>.
/// </summary>
public readonly record struct KsRaidSoldItem(EntityUid Uid, EntProtoId? Prototype, int Units, double UnitPrice, int RaidStamp);

/// <summary>
///     What a sale would be (<see cref="KsSharedRaidSellPointSystem.QuoteSale"/>): every entity it takes, contents
///         before their container, what of them sells, and the sum. <paramref name="Value"/> and
///         <paramref name="BonusValue"/> are in price units before the hatch's rate; <paramref name="Scrip"/>, the whole
///         payment, and <paramref name="BonusScrip"/>, the share of it the bonus adds, are null for a closed hatch.
/// </summary>
public readonly record struct KsRaidSaleQuote(
    IReadOnlyList<EntityUid> Sellable,
    IReadOnlyList<KsRaidSoldItem> SoldItems,
    int ItemCount,
    double Value,
    double BonusValue,
    Color? BonusColor,
    int? Scrip,
    int? BonusScrip);

/// <summary>
///     Raised on the sell hatch to ask what a sale is worth beyond its items' prices. A pure Get, raised on both
///         sides and by the window, so the client shows what the server pays: handlers change only
///         <see cref="BonusValue"/>, in price units before the hatch's rate.
/// </summary>
[ByRefEvent]
public record struct KsRaidGetSaleBonusEvent(EntityUid Seller, IReadOnlyList<KsRaidSoldItem> Items)
{
    public double BonusValue;

    /// <summary>
    ///     The colour the bonus is shown in, from the first reward that has one; null: the usual.
    /// </summary>
    public Color? BonusColor;
}

/// <summary>
///     Raised on the sell hatch once a sale is paid, before its items are disposed of, so they still exist. Handlers
///         may act on it (the server's claim missions); on a client it is predicted and nothing there may act on the
///         ledger.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidSoldEvent(EntityUid Seller, IReadOnlyList<KsRaidSoldItem> Items, int Scrip);
