using System.Numerics;
using Content.Client._KS14.Portal;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Planet;

/// <summary>
///     Draws what lies across each edge of a wrapping planet past that edge.
/// </summary>
/// <remarks>
///     Under the entities, so that someone standing across the edge is drawn whole over the view rather than cut off by
///         it; there is no ground past the edge for the view to cover. Below the viewer's FOV too, so that walls on this
///         side still hide what is across; the views themselves were rendered with the FOV of an eye across the edge, so
///         walls over there hide things as well. Unshaded, as the views were lit in their own passes.
/// </remarks>
public sealed partial class KsPlanetWrapOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";

    private readonly ShaderInstance _unshaded;
    private KsPlanetWrapRenderSystem? _wrapSystem;

    public KsPlanetWrapOverlay()
    {
        IoCManager.InjectDependencies(this);
        _unshaded = _prototypes.Index(UnshadedShader).Instance();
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

        worldHandle.UseShader(_unshaded);
        worldHandle.SetTransform(Matrix3x2.Identity);

        foreach (var draw in _wrapSystem!.ActiveDraws)
        {
            if (draw.MapId == args.MapId)
                worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, draw.Texture, draw.Vertices);
        }

        worldHandle.UseShader(null);
    }
}
