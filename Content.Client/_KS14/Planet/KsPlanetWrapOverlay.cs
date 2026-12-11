using System.Numerics;
using Content.Client._KS14.Portal;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;

namespace Content.Client._KS14.Planet;

/// <summary>
///     Draws what lies across each edge of a wrapping planet past that edge.
/// </summary>
/// <remarks>
///     Under the entities, so that someone standing across the edge is drawn whole over the view rather than cut off by
///         it; there is no ground past the edge for the view to cover. Lit, like the ground: the views are rendered
///         unlit, and this viewport's lighting and FOV, with the copies of lights and occluders across the edge, shade
///         them as one with this side.
/// </remarks>
public sealed partial class KsPlanetWrapOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    [Dependency] private IEntityManager _entityManager = default!;

    private KsPlanetWrapRenderSystem? _wrapSystem;

    public KsPlanetWrapOverlay()
    {
        IoCManager.InjectDependencies(this);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _wrapSystem ??= _entityManager.System<KsPlanetWrapRenderSystem>();

        return !KsPortalRenderSystem.PassActive &&
               _wrapSystem.ActiveViewport == args.Viewport &&
               _wrapSystem.ActiveDraws.Count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var worldHandle = args.WorldHandle;

        worldHandle.SetTransform(Matrix3x2.Identity);

        foreach (var draw in _wrapSystem!.ActiveDraws)
        {
            if (draw.MapId == args.MapId)
                worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, draw.Texture, draw.Vertices);
        }
    }
}
