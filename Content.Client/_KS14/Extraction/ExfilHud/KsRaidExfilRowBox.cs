using Content.Client._KS14.Tgui;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     The flat background of a line of the exfil panel, drawn down to the line below it. A control's position and its
///         size are cut to whole pixels separately, so at most UI scales some neighbours are laid out a pixel apart, and
///         the game shows between them. The corners that are the panel's own are rounded, as tgui's are.
/// </summary>
public sealed class KsRaidExfilRowBox : StyleBox
{
    /// <summary>
    ///     In virtual pixels: between tgui's buttons and its menus.
    /// </summary>
    private const float CornerRadius = 3f;

    private readonly KsTguiStyleBox _roundedBox = new();

    public Color BackgroundColor;

    public bool TopLeft;
    public bool TopRight;
    public bool BottomRight;
    public bool BottomLeft;

    /// <summary>
    ///     What is painted for a line laid out as <paramref name="box"/>, in pixels. The line below is drawn after, over
    ///         the pixel too many where there was no gap.
    /// </summary>
    public static UIBox2 GetPainted(UIBox2 box)
    {
        return new UIBox2(box.Left, box.Top, box.Right, box.Bottom + 1f);
    }

    protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale)
    {
        // With nothing below it, it ends where it was laid out: a pixel further its corners would be clipped.
        var painted = BottomLeft && BottomRight ? box : GetPainted(box);
        if (!TopLeft && !TopRight && !BottomRight && !BottomLeft)
        {
            handle.DrawRect(painted, BackgroundColor);
            return;
        }

        _roundedBox.BackgroundColor = BackgroundColor;
        _roundedBox.RadiusTopLeft = TopLeft ? CornerRadius : 0f;
        _roundedBox.RadiusTopRight = TopRight ? CornerRadius : 0f;
        _roundedBox.RadiusBottomRight = BottomRight ? CornerRadius : 0f;
        _roundedBox.RadiusBottomLeft = BottomLeft ? CornerRadius : 0f;
        _roundedBox.Draw(handle, painted, uiScale);
    }
}
