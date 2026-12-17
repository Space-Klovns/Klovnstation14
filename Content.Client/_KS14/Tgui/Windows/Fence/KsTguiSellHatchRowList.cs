using System.Numerics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Tgui.Windows.Fence;

/// <summary>
///     The rows of <see cref="KsTguiSellHatchWindow"/>, one under another, with their where and price columns as wide as
///         the widest entry in any row, so the columns line up and take no more room than the text needs. Where is
///         capped, and a longer one is cut short with its full text in the row's tooltip.
/// </summary>
public sealed class KsTguiSellHatchRowList : BoxContainer
{
    /// <summary>
    ///     The most the where column takes, so a long container name can't squeeze the item names.
    /// </summary>
    public const float WhereMaxWidth = 150f;

    public KsTguiSellHatchRowList()
    {
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 2; // KsTguiList's 2px between rows
        HorizontalExpand = true;
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var whereWidth = 0f;
        var priceWidth = 0f;
        foreach (var child in Children)
        {
            if (child is not KsTguiSellHatchRow row)
                continue;

            whereWidth = MathF.Max(whereWidth, row.WhereLabel.FullTextWidth);
            priceWidth = MathF.Max(priceWidth, row.PriceLabel.FullTextWidth);
        }

        // Rounded up, so the text never lands a fraction of a pixel past its column.
        whereWidth = MathF.Ceiling(MathF.Min(whereWidth, WhereMaxWidth));
        priceWidth = MathF.Ceiling(priceWidth);
        foreach (var child in Children)
        {
            if (child is KsTguiSellHatchRow row)
                row.SetColumnWidths(whereWidth, priceWidth);
        }

        return base.MeasureOverride(availableSize);
    }
}
