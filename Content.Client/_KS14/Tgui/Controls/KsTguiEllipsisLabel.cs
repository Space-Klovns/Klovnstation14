using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     A one-line label with tgui's <c>text-overflow: ellipsis</c>: it takes the width its parent gives it and shows as
///         much of <see cref="FullText"/> as fits, ending in "…" when cut. Like a clipped <see cref="Label"/>, it asks
///         for no width of its own, so give it width (<c>HorizontalExpand</c>, <c>SetWidth</c>); unlike one, it never
///         cuts a letter in half or runs its text up to the edge.
/// </summary>
public sealed class KsTguiEllipsisLabel : Label
{
    private string _fullText = string.Empty;

    public KsTguiEllipsisLabel()
    {
        ClipText = true;
    }

    /// <summary>
    ///     The text in full; <see cref="Label.Text"/> is what is shown of it.
    /// </summary>
    public string FullText
    {
        get => _fullText;
        set
        {
            if (_fullText == value)
                return;

            _fullText = value;
            Text = value;
        }
    }

    /// <summary>
    ///     Whether the text is cut short at the width the label was last given.
    /// </summary>
    public bool IsCut => Text != _fullText;

    /// <summary>
    ///     How wide the whole <see cref="FullText"/> is in this label's font.
    /// </summary>
    public float FullTextWidth => TextWidth(_fullText);

    /// <summary>
    ///     The width of a string in this label's font, in virtual pixels.
    /// </summary>
    public float TextWidth(string text)
    {
        return KsTguiEllipsis.TextWidth(LabelFont(), UIScale, text);
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var shown = KsTguiEllipsis.Cut(LabelFont(), UIScale, _fullText, finalSize.X);
        if (Text != shown)
            Text = shown;

        return base.ArrangeOverride(finalSize);
    }

    private Font LabelFont()
    {
        if (FontOverride is { } font)
            return font;

        return TryGetStyleProperty<Font>(StylePropertyFont, out var styled)
            ? styled
            : UserInterfaceManager.ThemeDefaults.LabelFont;
    }
}
