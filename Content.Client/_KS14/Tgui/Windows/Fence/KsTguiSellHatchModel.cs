namespace Content.Client._KS14.Tgui.Windows.Fence;

/// <summary>
///     What <see cref="KsTguiSellHatchWindow"/> shows, built by the hatch's bound user interface from state the client
///         already has. Rows are in the order the player carries them, each container before what it holds.
/// </summary>
/// <param name="Rows">One per carried item that sells.</param>
/// <param name="HiddenCount">Carried items that don't sell, counted under the list.</param>
/// <param name="SellRate">Scrip per unit of price; null while the hatch is shut.</param>
/// <param name="Balance">The player's scrip, or null where the client doesn't know it.</param>
public sealed record KsTguiSellHatchModel(
    IReadOnlyList<KsTguiSellHatchRowModel> Rows,
    int HiddenCount,
    float? SellRate,
    int? Balance)
{
    /// <summary>
    ///     What one sale of these rows pays: the loot they cover, each unit once (a row and the bag it is in), summed,
    ///         then rounded down once, as the hatch pays. Zero while the hatch is shut.
    /// </summary>
    public int ScripFor(IReadOnlyCollection<KsTguiSellHatchRowModel> rows, out int itemCount)
    {
        var picked = new HashSet<EntityUid>(rows.Count);
        foreach (var row in rows)
        {
            picked.Add(row.Uid);
        }

        var covered = CoveredBy(picked);
        var value = 0d;
        itemCount = 0;
        foreach (var row in Rows)
        {
            if (!picked.Contains(row.Uid) && !covered.Contains(row.Uid))
                continue;

            value += row.OwnValue;
            itemCount++;
        }

        return SellRate is { } sellRate ? (int) Math.Floor(value * sellRate) : 0;
    }

    /// <summary>
    ///     The rows that a row in <paramref name="picked"/> above them, the bag they are in, sells along: every row
    ///         under a picked one, at any depth. One pass, as a container's row comes before its contents'.
    /// </summary>
    public HashSet<EntityUid> CoveredBy(IReadOnlySet<EntityUid> picked)
    {
        var covered = new HashSet<EntityUid>();
        foreach (var row in Rows)
        {
            if (row.ParentRowUid is { } parentUid && (picked.Contains(parentUid) || covered.Contains(parentUid)))
                covered.Add(row.Uid);
        }

        return covered;
    }
}

/// <summary>
///     One item that sells, as a row of <see cref="KsTguiSellHatchWindow"/>.
/// </summary>
/// <param name="Uid">The item.</param>
/// <param name="ParentRowUid">The nearest row it is inside (a loot bag), which sells it along; null if none.</param>
/// <param name="Indent">How many rows it is inside.</param>
/// <param name="Name">Its name in the player's language, with the loot share of a stack that is only partly loot.</param>
/// <param name="Where">Where it is: a hand, a slot, or the item it is in.</param>
/// <param name="ParentName">The name of <paramref name="ParentRowUid"/>'s item, for the tooltip; null without one.</param>
/// <param name="OwnValue">Its own loot's value before the rate, not counting what it holds.</param>
/// <param name="Scrip">What selling this row alone pays, with all the loot inside it; null while the hatch is shut.</param>
/// <param name="DropsContents">It holds things that don't sell, which a sale puts down beside the seller.</param>
public sealed record KsTguiSellHatchRowModel(
    EntityUid Uid,
    EntityUid? ParentRowUid,
    int Indent,
    string Name,
    string Where,
    string? ParentName,
    double OwnValue,
    int? Scrip,
    bool DropsContents);
