using Robust.Client.Graphics;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     tgui's <c>text-overflow: ellipsis</c>: text measured in a font and cut to a width with a trailing "…". Shared by
///         <see cref="KsTguiButton.EllipsisText"/> and <see cref="KsTguiEllipsisLabel"/>.
/// </summary>
public static class KsTguiEllipsis
{
    public const string Mark = "…";

    /// <summary>
    ///     The width of a string in a font, in virtual pixels.
    /// </summary>
    public static float TextWidth(Font font, float uiScale, string text)
    {
        var width = 0f;
        foreach (var rune in text.EnumerateRunes())
        {
            if (font.TryGetCharMetrics(rune, uiScale, out var metrics))
                width += metrics.Advance;
        }

        return width / uiScale;
    }

    /// <summary>
    ///     <paramref name="full"/> if it fits in <paramref name="room"/>, otherwise its longest start that fits with "…"
    ///         after it.
    /// </summary>
    public static string Cut(Font font, float uiScale, string full, float room)
    {
        if (TextWidth(font, uiScale, full) <= room)
            return full;

        var markWidth = TextWidth(font, uiScale, Mark);
        var low = 0;
        var high = full.Length;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (TextWidth(font, uiScale, full[..middle]) + markWidth <= room)
                low = middle;
            else
                high = middle - 1;
        }

        return full[..low].TrimEnd() + Mark;
    }
}
