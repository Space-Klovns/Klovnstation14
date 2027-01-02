using System.Numerics;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Weapons.Ranged.AimRecoil;

/// <summary>
///     Draws the round gun crosshair with its arcs going around it. Upstream's sprite has a wide gap in its lower right, for
///         the held gun's icon. The one drawn here is the same with that gap closed (_KS14/Interface/Misc), so that it does
///         not go around too, and the gap is left out here: an arc goes out of sight as it reaches it, and comes out on the
///         other side.
/// </summary>
public sealed partial class KsGunSightRenderer
{
    /// <summary>
    ///     Where the gap starts and ends, clockwise from the right, as upstream's sprite has it.
    /// </summary>
    public static readonly Angle GapStart = Angle.FromDegrees(27);

    /// <inheritdoc cref="GapStart"/>
    public static readonly Angle GapEnd = Angle.FromDegrees(79);

    /// <summary>
    ///     How far the arcs go around each second, clockwise.
    /// </summary>
    private static readonly Angle Speed = Angle.FromDegrees(45);

    /// <summary>
    ///     The share of the sprite's width from its middle within which nothing turns: the open bolt sign.
    /// </summary>
    private const float SignRadius = 0.325f;

    private const float OuterRadius = 0.5f;
    private const int Segments = 48;

    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    private readonly DrawVertexUV2D[] _vertices = new DrawVertexUV2D[(Segments + 1) * 2];

    public KsGunSightRenderer()
    {
        IoCManager.InjectDependencies(this);
    }

    /// <summary>
    ///     Draws <paramref name="sight"/>, <paramref name="size"/> pixels wide, around <paramref name="center"/>.
    /// </summary>
    public void Draw(DrawingHandleScreen handle, Texture sight, Vector2 center, float size, Color color)
    {
        var spin = _configurationManager.GetCVar(CCVars.ReducedMotion)
            ? Angle.Zero
            : new Angle(_gameTiming.RealTime.TotalSeconds * Speed.Theta % Math.Tau);

        // DrawPrimitives takes no part of a texture, only the whole one.
        var source = sight;
        var region = new UIBox2(0f, 0f, sight.Width, sight.Height);
        if (sight is AtlasTexture atlasTexture)
        {
            source = atlasTexture.SourceTexture;
            region = atlasTexture.SubRegion;
        }

        FillRing(_vertices, center, size, SignRadius, OuterRadius, GapEnd, GapStart + Math.Tau, spin, region, source.Size);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, source, _vertices, color);

        FillRing(_vertices, center, size, 0f, SignRadius, Angle.Zero, new Angle(Math.Tau), Angle.Zero, region, source.Size);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, source, _vertices, color);
    }

    /// <summary>
    ///     Fills <paramref name="vertices"/> with a triangle strip of a part of a ring.
    /// </summary>
    /// <param name="inner">The ring's inner radius, as a share of <paramref name="size"/>.</param>
    /// <param name="outer">The ring's outer radius, likewise.</param>
    /// <param name="from">Where the part starts, clockwise from the right.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="spin">How far the picture in it is turned, clockwise.</param>
    /// <param name="region">The part of the source texture to show, in its pixels from the top left.</param>
    public static void FillRing(DrawVertexUV2D[] vertices, Vector2 center, float size, float inner, float outer, Angle from, Angle to, Angle spin, UIBox2 region, Vector2i sourceSize)
    {
        var steps = vertices.Length / 2 - 1;
        for (var step = 0; step <= steps; step++)
        {
            // Y goes down on the screen and in the region, so a growing angle is clockwise in both.
            var angle = from + (to - from) * ((double)step / steps);
            var direction = angle.ToVec();
            var sourceDirection = (angle - spin).ToVec();
            vertices[step * 2] = GetVertex(inner);
            vertices[step * 2 + 1] = GetVertex(outer);

            DrawVertexUV2D GetVertex(float radius)
            {
                var pixel = region.TopLeft + (new Vector2(0.5f, 0.5f) + sourceDirection * radius) * region.Size;
                return new DrawVertexUV2D(center + direction * radius * size, new Vector2(pixel.X / sourceSize.X, 1f - pixel.Y / sourceSize.Y));
            }
        }
    }
}
