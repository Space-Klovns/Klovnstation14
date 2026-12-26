using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     The caution sign on the exfil panel's alert: a triangle with an exclamation mark, drawn in lines like
///         <see cref="KsRaidExfilIcon"/>, whose size it shares.
/// </summary>
public sealed class KsRaidCautionIcon : Control
{
    public Color Color = Color.White;

    public KsRaidCautionIcon()
    {
        MinSize = new Vector2(KsRaidExfilIcon.IconSize, KsRaidExfilIcon.IconSize);
        VerticalAlignment = VAlignment.Center;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var scale = KsRaidExfilIcon.IconSize * UIScale / KsRaidExfilIcon.DesignSize;
        Vector2 At(float x, float y) => new Vector2(x, y) * scale;

        // The sign, twice for a thicker line.
        for (var inset = 0f; inset < 1f; inset += 0.5f)
        {
            var top = At(9f, 1.5f + inset * 2f);
            var left = At(1f + inset * 1.7f, 16f - inset);
            var right = At(17f - inset * 1.7f, 16f - inset);
            handle.DrawLine(top, left, Color);
            handle.DrawLine(left, right, Color);
            handle.DrawLine(right, top, Color);
        }

        // The exclamation mark.
        handle.DrawRect(new UIBox2(At(8.2f, 6.5f), At(9.8f, 11.3f)), Color);
        handle.DrawRect(new UIBox2(At(8.2f, 12.5f), At(9.8f, 14f)), Color);
    }
}
