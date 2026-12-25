using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     The exit glyph on the folded exfil panel: a doorway with an arrow going out of it, drawn in lines so it follows
///         the UI scale and needs no texture.
/// </summary>
public sealed class KsRaidExfilIcon : Control
{
    private const float IconSize = 26f;

    /// <summary>
    ///     The side of the square the glyph's coordinates are given in, whatever size it is drawn at.
    /// </summary>
    private const float DesignSize = 18f;

    public Color Color = Color.White;

    public KsRaidExfilIcon()
    {
        MinSize = new Vector2(IconSize, IconSize);
        VerticalAlignment = VAlignment.Center;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = UIScale;
        var width = IconSize * scale;
        var origin = PixelPosition;
        Vector2 At(float x, float y) => new Vector2(origin.X, origin.Y) + new Vector2(x, y) * (width / DesignSize);

        // The doorway, open on the right.
        handle.DrawLine(At(11f, 1.5f), At(2f, 1.5f), Color);
        handle.DrawLine(At(2f, 1.5f), At(2f, 16.5f), Color);
        handle.DrawLine(At(2f, 16.5f), At(11f, 16.5f), Color);
        handle.DrawLine(At(2.5f, 1.5f), At(2.5f, 16.5f), Color);

        // The arrow out of it.
        handle.DrawLine(At(6f, 9f), At(16f, 9f), Color);
        handle.DrawLine(At(6f, 9.5f), At(16f, 9.5f), Color);
        handle.DrawLine(At(16f, 9f), At(12.5f, 5.5f), Color);
        handle.DrawLine(At(16f, 9.5f), At(12.5f, 13f), Color);
    }
}
