using Content.Client._KS14.OverlayZIndex;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.LaserSight;

/// <summary>
///     Draws the on-screen colour of every ordinary laser sight in world space, lit: in darkness its light comes from
///         <see cref="KsLaserSightEmissiveOverlay"/>. Infrared ones are <see cref="KsLaserSightInfraredOverlay"/>'s.
/// </summary>
[Virtual]
public partial class KsLaserSightOverlay : Overlay
{
    [Dependency] private KsLaserSightOverlaySystem _laserSightOverlaySystem = default!;

    private readonly KsLaserSightBeamDrawer _beamDrawer = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    /// <summary>
    ///     Which beams this pass draws: infrared ones, or every other.
    /// </summary>
    protected virtual bool DrawsInfrared => false;

    /// <summary>
    ///     The shader the beams are drawn with; null draws them lit.
    /// </summary>
    protected virtual ShaderInstance? GetShader()
    {
        return null;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _laserSightOverlaySystem.HasSegmentsOn(args.MapId, DrawsInfrared);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var worldHandle = args.WorldHandle;
        var worldBounds = args.WorldBounds;

        // A beam narrower than a pixel is drawn only where it covers a pixel's centre: a whole line or none of it.
        var pixelWidth = args.Viewport.Size.X > 0 ? worldBounds.Box.Width / args.Viewport.Size.X : 0f;

        worldHandle.UseShader(GetShader());

        var segments = _laserSightOverlaySystem.Segments;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (segment.MapId != args.MapId || segment.Infrared != DrawsInfrared)
                continue;

            var coreWidth = MathF.Max(segment.Width, MathF.Max(pixelWidth, 0.01f));

            var widest = KsLaserSightOverlaySystem.GetBeamBox(segment, MathF.Max(coreWidth, segment.GlowWidth));
            if (!worldBounds.CalcBoundingBox().Intersects(widest.CalcBoundingBox()))
                continue;

            if (segment.GlowWidth > coreWidth && segment.GlowAlpha > 0f)
            {
                var glowColor = segment.Color.WithAlpha(segment.Color.A * segment.GlowAlpha);
                _beamDrawer.Draw(worldHandle, segment, segment.GlowWidth, glowColor);
            }

            _beamDrawer.Draw(worldHandle, segment, coreWidth, segment.Color);
        }

        worldHandle.UseShader(null);
    }
}

/// <summary>
///     Draws the infrared laser sights, which only a viewer with night vision on is given
///         (<see cref="KsLaserSightOverlaySystem.ViewerSeesInfrared"/>), over the night vision shader rather than under
///         it: that shader turns the screen it samples into a saturated phosphor image, where a thin beam drawn before
///         it is lost. Unshaded, as the goggles show the beam itself, not what light falls on it.
/// </summary>
public sealed partial class KsLaserSightInfraredOverlay : KsLaserSightOverlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";

    [Dependency] private IPrototypeManager _prototypeManager = default!;

    public static readonly int ContentZIndex = WorldSpaceBelowFovZIndex.InfraredLaserSight.ToZIndex();

    protected override bool DrawsInfrared => true;

    public KsLaserSightInfraredOverlay()
    {
        ZIndex = ContentZIndex;
    }

    protected override ShaderInstance? GetShader()
    {
        return _prototypeManager.Index(UnshadedShader).Instance();
    }
}
