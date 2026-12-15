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
    ///     What one sale of these rows pays by their prices alone, before any bonus: their loot summed, then rounded
    ///         down once, as the hatch pays. The rows are a selection, so a bag's contents are among them already. Zero
    ///         while the hatch is shut. The bound user interface replaces it with the hatch's own quote.
    /// </summary>
    public int ScripFor(IReadOnlyCollection<KsTguiSellHatchRowModel> rows)
    {
        var value = 0d;
        foreach (var row in rows)
        {
            value += row.OwnValue;
        }

        return SellRate is { } sellRate ? (int) Math.Floor(value * sellRate) : 0;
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
/// <param name="BountyScrip">What this row alone earns beyond <paramref name="Scrip"/> because the board wants
///     something in it, already at the hatch's rate; null if nothing.</param>
/// <param name="BountyColor">The colour its reward asks for; null: the usual.</param>
public sealed record KsTguiSellHatchRowModel(
    EntityUid Uid,
    EntityUid? ParentRowUid,
    int Indent,
    string Name,
    string Where,
    string? ParentName,
    double OwnValue,
    int? Scrip,
    bool DropsContents,
    int? BountyScrip = null,
    Color? BountyColor = null);
