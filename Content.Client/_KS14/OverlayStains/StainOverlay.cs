using System.Numerics;
using Content.Client.Graphics;
using Content.Client._KS14.ArcVisibility;
using Content.Client._KS14.Graphics;
using Content.Shared._KS14.OverlayStains;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.OverlayStains;

public sealed partial class StainOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> BlackShaderId = "KsBlack";
    private static readonly ProtoId<ShaderPrototype> StencilMaskShaderId = "StencilMask";
    private static readonly ProtoId<ShaderPrototype> StencilEqualDrawShaderId = "StencilEqualDraw";

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;

    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private ArcVisibilitySystem _arcVisibilitySystem = default!;

    /// <summary>
    ///     Arc a stain is visible within, based on <see cref="Shared._KS14.CCVar.KsCCVars.StainArcDegrees"/>.
    /// </summary>
    public Angle StainArc = Angle.FromDegrees(180d);

    [Dependency] private EntityQuery<TransformComponent> _transformQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    private List<Entity<MapGridComponent>> _grids = new();
    private HashSet<Entity<StainableComponent>> _intersectingEntities = new();

    private readonly OverlayResourceCache<CachedResources> _resources = new();

    private ShaderInstance _blackShader = default!;
    private ShaderInstance _stencilMaskShader = default!;
    private ShaderInstance _stencilEqualDrawShader = default!;

    // see: DoAfterOverlay.cs
    private const float Scale = 1f;
    private const float DblPixelsPerMeter = 2f * EyeManager.PixelsPerMeter;

    /// <summary>
    ///     How far outside the view an entity's stains are still drawn: they sit within a tile or so of it.
    /// </summary>
    private const float CullMargin = 2f;

    private static readonly Matrix3x2 ScaleMatrix = Matrix3Helpers.CreateScale(new Vector2(Scale, Scale));

    public StainOverlay()
    {
        ZIndex = (int)Shared.DrawDepth.DrawDepth.WallTops;
    }

    public void Initialise()
    {
        _blackShader = _prototypeManager.Index(BlackShaderId).Instance();
        _stencilMaskShader = _prototypeManager.Index(StencilMaskShaderId).Instance();
        _stencilEqualDrawShader = _prototypeManager.Index(StencilEqualDrawShaderId).Instance();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (!base.BeforeDraw(args))
            return false;

        return _entityManager.KsAnyOnMap<StainedComponent>(args.MapId) ||
               _entityManager.KsAnyOnMap<KsKeptPredictedStainsComponent>(args.MapId);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var viewport = args.Viewport;
        var mapId = args.MapId;
        var worldBounds = args.WorldBounds;
        var worldHandle = args.WorldHandle;
        //var color = Color.Red;
        var target = viewport.RenderTarget;
        var lightScale = target.Size / (Vector2)viewport.Size;
        var scale = viewport.RenderScale / (Vector2.One / lightScale);
        var invMatrix = viewport.GetWorldToLocalMatrix();
        var eyeRotation = viewport.Eye?.Rotation ?? Angle.Zero;

        var res = _resources.GetForViewport(viewport, static _ => new CachedResources());

        if (res.StainTarget?.Texture.Size != target.Size)
        {
            res.StainTarget?.Dispose();
            res.StainTarget = _clyde.CreateRenderTarget(target.Size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: "stain-stencil-target");
        }

        // Need to do stencilling after blur as it will nuke it.
        // Draw stencil for the grid so we don't draw in space.
        worldHandle.UseShader(_blackShader);
        args.WorldHandle.RenderInRenderTarget(res.StainTarget,
            () => DrawStencil(worldHandle, mapId, worldBounds, invMatrix, eyeRotation),
            Color.Transparent);

        worldHandle.SetTransform(Matrix3x2.Identity);

        // draw the stencil texture we made to the depth buffer
        worldHandle.UseShader(_stencilMaskShader);
        worldHandle.DrawTextureRect(res.StainTarget.Texture, worldBounds);

        // Only draw stains where the stencil was set above, i.e. on top of walls.
        worldHandle.UseShader(_stencilEqualDrawShader);

        DrawStains(worldHandle, viewport, mapId, worldBounds.CalcBoundingBox().Enlarged(CullMargin));

        worldHandle.SetTransform(Matrix3x2.Identity);
        worldHandle.UseShader(null);
    }

    /// <summary>
    ///     Draws the box of everything in view that takes stains, for stains to show only on top of it.
    /// </summary>
    private void DrawStencil(DrawingHandleWorld worldHandle, MapId mapId, Box2Rotated worldBounds, Matrix3x2 invMatrix, Angle eyeRotation)
    {
        var worldBoundBox = worldBounds.CalcBoundingBox();

        _grids.Clear();
        _mapSystem.FindGridsIntersecting(mapId, worldBounds, ref _grids);

        foreach (var grid in _grids)
        {
            var gridInvMatrix = _transformSystem.GetInvWorldMatrix(grid, _transformQuery);
            var localBounds = gridInvMatrix.TransformBox(worldBoundBox);

            _intersectingEntities.Clear();
            _entityLookupSystem.GetLocalEntitiesIntersecting(grid.Owner, localBounds, _intersectingEntities, flags: LookupFlags.Static | LookupFlags.Uncontained);
            if (_intersectingEntities.Count == 0)
                continue;

            var worldMatrix = _transformSystem.GetWorldMatrix(grid, _transformQuery);
            var localMatrix = Matrix3x2.Multiply(worldMatrix, invMatrix);
            worldHandle.SetTransform(localMatrix);

            // Masked by each sprite's bounding box, which for the full-tile walls and windows that take stains
            //      is the sprite itself.
            foreach (var uid in _intersectingEntities)
            {
                if (!_transformQuery.TryGetComponent(uid, out var transformComponent) ||
                    !_spriteQuery.TryGetComponent(uid, out var spriteComponent))
                    continue;

                var bounds = _spriteSystem.CalculateBounds((uid, spriteComponent), transformComponent.Coordinates.Position, transformComponent.LocalRotation, eyeRotation);
                worldHandle.DrawRect(bounds, Color.Black);
            }
        }
    }

    private void DrawStains(DrawingHandleWorld worldHandle, IClydeViewport viewport, MapId mapId, Box2 viewBounds)
    {
        var realTime = _gameTiming.RealTime;

        // stains sit on the same surfaces directional wallmounts do, so they fade with the eye the same way.
        // with FOV or lighting off you can see everything anyway, so there is nothing to hide and we skip it entirely
        var eyeState = default(ArcVisibilityEyeState);
        var fadeStains = viewport.Eye is { DrawFov: true, DrawLight: true }
            && _arcVisibilitySystem.TryGetEyeState(viewport, out eyeState);

        var stainedEnumerator = _entityManager.KsEntitiesOnMap<StainedComponent>(mapId);
        while (stainedEnumerator.MoveNext(out _, out var stainedComponent, out var transformComponent))
        {
            if (stainedComponent.Stains.Count == 0 ||
                !viewBounds.Contains(_transformSystem.GetWorldPosition(transformComponent)))
                continue;

            var frame = BeginEntityStains(worldHandle, transformComponent, fadeStains);
            foreach (var stain in stainedComponent.Stains)
                DrawStain(worldHandle, frame, stain, eyeState, realTime);
        }

        // And those this client has predicted, until the server's own are among the above.
        var keptEnumerator = _entityManager.KsEntitiesOnMap<KsKeptPredictedStainsComponent>(mapId);
        while (keptEnumerator.MoveNext(out _, out var keptComponent, out var transformComponent))
        {
            if (!viewBounds.Contains(_transformSystem.GetWorldPosition(transformComponent)))
                continue;

            var frame = BeginEntityStains(worldHandle, transformComponent, fadeStains);
            foreach (var keptStain in keptComponent.Stains)
                DrawStain(worldHandle, frame, keptStain.Stain, eyeState, realTime);
        }
    }

    /// <summary>
    ///     Points <paramref name="worldHandle"/> at the frame the stains of an entity are placed in.
    /// </summary>
    private StainFrame BeginEntityStains(DrawingHandleWorld worldHandle, TransformComponent transformComponent, bool fadeStains)
    {
        var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(transformComponent);

        // stains are placed in the frame of whatever the entity is on, so they do not turn with the entity itself
        var stainRotation = worldRotation - transformComponent.LocalRotation;
        var worldMatrix = Matrix3Helpers.CreateTransform(worldPosition, stainRotation);

        worldHandle.SetTransform(Matrix3x2.Multiply(ScaleMatrix, worldMatrix));

        // stains on something you can see straight through, like a window, have no hidden side to fade out
        return new StainFrame(worldPosition, stainRotation, fadeStains && _arcVisibilitySystem.IsOnOccludedTile(transformComponent));
    }

    private void DrawStain(DrawingHandleWorld worldHandle, in StainFrame frame, StainData stain, in ArcVisibilityEyeState eyeState, TimeSpan realTime)
    {
        var color = stain.Color;

        if (frame.Fade)
        {
            if (!_arcVisibilitySystem.TryGetArcAlpha(eyeState, frame.WorldPosition, frame.Rotation, stain.Direction, StainArc, stain.Color.A, out var alpha))
                return;

            color = stain.Color.WithAlpha(alpha);
        }

        var texture = _spriteSystem.GetFrame(stain.Texture, realTime);
        var halfTextureWidth = texture.Width / DblPixelsPerMeter;
        var halfTextureHeight = texture.Height / DblPixelsPerMeter;

        worldHandle.DrawTexture(
            texture,
            new Vector2(stain.Offset.X - halfTextureWidth, stain.Offset.Y - halfTextureHeight),
            angle: new Angle(stain.Rotation * MathF.Tau), modulate: color
        );
    }

    /// <summary>
    ///     Where the stains of one entity are placed, and whether they fade with the side they are seen from.
    /// </summary>
    private readonly record struct StainFrame(Vector2 WorldPosition, Angle Rotation, bool Fade);

    protected override void DisposeBehavior()
    {
        _resources.Dispose();
        base.DisposeBehavior();
    }

    private sealed class CachedResources : IDisposable
    {
        public IRenderTexture? StainTarget;

        public void Dispose()
        {
            StainTarget?.Dispose();
        }
    }
}
