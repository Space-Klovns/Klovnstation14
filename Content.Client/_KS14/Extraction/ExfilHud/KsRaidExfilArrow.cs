using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     The arrow at the end of an exfil panel row, pointing at the exit as the player sees the world.
/// </summary>
public sealed class KsRaidExfilArrow : Control
{
    private const float ArrowSize = 16f;

    private readonly Vector2[] _vertices = new Vector2[6];

    public Color Color = Color.White;

    /// <summary>
    ///     Where it points, counterclockwise from the right of the screen; null draws nothing, and keeps the room.
    /// </summary>
    public Angle? Direction;

    public KsRaidExfilArrow()
    {
        MinSize = new Vector2(ArrowSize, ArrowSize);
        VerticalAlignment = VAlignment.Center;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        if (Direction is not { } direction)
            return;

        // The handle's origin is this control's own corner.
        var center = (Vector2)PixelSize / 2f;
        var radius = ArrowSize * UIScale / 2f;

        // The screen's Y goes down.
        Vector2 At(float forward, float side)
        {
            var offset = direction.RotateVec(new Vector2(forward, side)) * radius;
            return center + new Vector2(offset.X, -offset.Y);
        }

        // A dart: two triangles sharing the line from the tip to the notch.
        var tip = At(1f, 0f);
        var notch = At(-0.35f, 0f);
        _vertices[0] = tip;
        _vertices[1] = At(-0.8f, 0.7f);
        _vertices[2] = notch;
        _vertices[3] = tip;
        _vertices[4] = notch;
        _vertices[5] = At(-0.8f, -0.7f);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _vertices, Color);
    }
}
