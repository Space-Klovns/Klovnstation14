using System.Numerics;
using Content.Client._KS14.OverlayZIndex;
using Content.Client.Graphics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;

namespace Content.Client._KS14.CrewVehicle.Interior;

/// <summary>
///     Draws what is outside a crew vehicle and above its hull (<see cref="KsCrewVehicleAboveHullSystem"/>) over the cabin
///         for whoever is inside, see-through, in two steps.
/// </summary>
/// <remarks>
///     <para>
///         In the backdrop's pass of the vehicle's map, before its entities: every such sprite is drawn into a target
///             the size of the viewport, in the engine's order and at the very pixels it would cover, then hidden for
///             the rest of the backdrop. The lighting the engine applies samples the light map at the fragment's place
///             in the current target, so in a target of the viewport's size the sprites are lit exactly as the backdrop
///             would have lit them, unshaded layers included (as <c>CloneLocalVisualsOverlay</c> relies on).
///     </para>
///     <para>
///         In the interior's pass, after its FOV: the target is laid over the view, unlit as it is lit already, at
///             <see cref="Shared._KS14.CrewVehicle.Interior.KsCrewVehicleInteriorComponent.AboveHullAlpha"/>. The sprites
///             are see-through as one layer, so where a rider overlaps the roof gun neither shows through the other.
///             After the FOV, as everything on the hull is in sight of it, though the cabin's walls hide the outside.
///     </para>
/// </remarks>
public sealed partial class KsCrewVehicleAboveHullOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities | OverlaySpace.WorldSpace;

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IClyde _clyde = default!;

    private readonly KsCrewVehicleAboveHullSystem _aboveHullSystem;
    private readonly SpriteSystem _spriteSystem;

    private readonly OverlayResourceCache<CachedRenderTexture> _targets = new();
    private readonly List<KsCrewVehicleAboveHullSprite> _sprites = new();
    private readonly Action _drawSpritesAction;

    // What the draw action needs, for the length of one RenderInRenderTarget: a closure would allocate every frame.
    private IClydeViewport? _drawViewport;
    private IRenderHandle? _drawRenderHandle;
    private Angle _drawEyeRotation;
    private float _drawScale;

    public KsCrewVehicleAboveHullOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = WorldSpaceBelowEntitiesZIndex.CrewVehicleAboveHull.ToZIndex();

        _aboveHullSystem = _entityManager.System<KsCrewVehicleAboveHullSystem>();
        _spriteSystem = _entityManager.System<SpriteSystem>();
        _drawSpritesAction = DrawSprites;
    }

    protected override void DisposeBehavior()
    {
        _targets.Dispose();

        base.DisposeBehavior();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _aboveHullSystem.IsActive(args.Viewport);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.Space == OverlaySpace.WorldSpaceBelowEntities)
            Capture(in args);
        else
            Composite(in args);
    }

    private void Capture(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye is not { } eye ||
            !_aboveHullSystem.TryGetBackdropPass(args.Viewport, args.MapId, out var hullUid))
            return;

        // A z-level stack can pass over the vehicle's map more than once; the last pass, its own level, is the one
        //      that counts, and each starts from every sprite as it really is.
        _aboveHullSystem.RestoreHidden();
        _aboveHullSystem.CollectAboveHull(hullUid, args.MapId, eye.Rotation, _sprites);
        if (_sprites.Count == 0)
        {
            _aboveHullSystem.SetCapture(null);
            return;
        }

        var target = GetTarget(args.Viewport);

        _drawViewport = args.Viewport;
        _drawRenderHandle = args.RenderHandle;
        _drawEyeRotation = eye.Rotation;
        _drawScale = GetViewportScale(args.Viewport, eye);

        args.WorldHandle.SetTransform(Matrix3x2.Identity);
        args.WorldHandle.UseShader(null);

        // Cleared to black, not Color.Transparent, which is white: the edges blend towards what is under them.
        args.WorldHandle.RenderInRenderTarget(target, _drawSpritesAction, new Color(0f, 0f, 0f, 0f));

        _drawViewport = null;
        _drawRenderHandle = null;

        _aboveHullSystem.Hide(_sprites);
        _aboveHullSystem.SetCapture(target.Texture);
        _sprites.Clear();
    }

    private void DrawSprites()
    {
        var viewport = _drawViewport!;
        var renderHandle = _drawRenderHandle!;
        var scale = new Vector2(_drawScale, _drawScale);

        foreach (var sprite in _sprites)
        {
            var spriteComponent = sprite.Sprite.Comp;

            // The eye's turn goes into the world rotation rather than DrawEntity's own, which turns the view the
            //      opposite way to a real viewport (CloneLocalVisualsOverlay has the whole story); RenderSprite picks
            //      the same RSI direction from the sum either way.
            renderHandle.DrawEntity(
                sprite.Sprite.Owner,
                viewport.WorldToLocal(sprite.WorldPosition),
                scale,
                sprite.WorldRotation + _drawEyeRotation,
                overrideDirection: spriteComponent.EnableDirectionOverride ? spriteComponent.DirectionOverride : null,
                sprite: spriteComponent,
                postShaders: _spriteSystem.GetPostShaders(spriteComponent));
        }
    }

    private void Composite(in OverlayDrawArgs args)
    {
        if (!_aboveHullSystem.TryGetCapture(args.Viewport, args.MapId, out var capture, out var alpha))
            return;

        // The interior eye covers the same pixels as the backdrop's stand-in, so the capture lies over its own view.
        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(null);
        handle.DrawTextureRect(capture, args.WorldBounds, Color.White.WithAlpha(alpha));
    }

    /// <summary>
    ///     How many target pixels one sprite pixel takes, from the matrix the viewport renders the world through.
    /// </summary>
    private static float GetViewportScale(IClydeViewport viewport, IEye eye)
    {
        eye.GetViewMatrix(out var viewMatrix, viewport.RenderScale);
        var scale = new Vector2(viewMatrix.M11, viewMatrix.M12).Length();
        return float.IsFinite(scale) && scale > 0f ? scale : 1f;
    }

    private IRenderTexture GetTarget(IClydeViewport viewport)
    {
        var cached = _targets.GetForViewport(viewport, static _ => new CachedRenderTexture());
        if (cached.RenderTexture?.Size != viewport.Size)
        {
            cached.RenderTexture?.Dispose();
            cached.RenderTexture = _clyde.CreateRenderTarget(
                viewport.Size,
                new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
                name: "ks-crew-vehicle-above-hull");
        }

        return cached.RenderTexture;
    }

    private sealed class CachedRenderTexture : IDisposable
    {
        public IRenderTexture? RenderTexture;

        public void Dispose()
        {
            RenderTexture?.Dispose();
        }
    }
}
