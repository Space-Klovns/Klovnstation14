using System.Numerics;
using System.Runtime.InteropServices;
using Content.Client.Graphics;
using Content.Shared.CCVar;
using Content.Shared.Maps;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Content.Client._KS14.OverlayZIndex; // KS14

namespace Content.Client.Light;

/// <summary>
/// Applies ambient-occlusion to the viewport.
/// </summary>
public sealed partial class AmbientOcclusionOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";
    private static readonly ProtoId<ShaderPrototype> StencilMaskShader = "StencilMask";
    private static readonly ProtoId<ShaderPrototype> StencilEqualDrawShader = "StencilEqualDraw";

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private Robust.Shared.Timing.IGameTiming _timing = default!; // KS14
    [Dependency] private IConfigurationManager _cfgManager = default!;
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    private List<Entity<MapGridComponent>> _cachedGrids = new();
    private readonly List<Entity<OccluderComponent, TransformComponent>> _cachedOccluders = new();
    private readonly List<Vector2> _aoVertices = new(4096);
    private readonly List<ushort> _aoIndices = new(6144);

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    private readonly OverlayResourceCache<CachedResources> _resources = new();

    // KS14 start: the render target callback and what it reads, held here so no closure is allocated every frame
    private readonly Action _ksDrawOccluders;
    private DrawingHandleWorld _ksWorldHandle = default!;
    private IClydeViewport _ksViewport = default!;
    private IRenderTexture _ksTarget = default!;
    private Robust.Shared.Map.MapId _ksMapId;
    private Box2 _ksWorldAabb;
    private Vector2 _ksScale;
    // KS14 end

    public AmbientOcclusionOverlay()
    {
        _ksDrawOccluders = KsDrawOccluders; // KS14
        IoCManager.InjectDependencies(this);
        ZIndex = WorldSpaceBelowEntitiesZIndex.AmbientOcclusion.ToZIndex(); // KS14: AfterLightTargetOverlay.ContentZIndex + 1 -> WorldSpaceBelowEntitiesZIndex.AmbientOcclusion
        SubscribeCVars(); // KS14: cache cvars rather than reading them every frame
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        /*
         * tl;dr
         * - we draw a black square on each "ambient occlusion" entity.
         * - we blur this.
         * - We apply it to the viewport.
         *
         * We do this while ignoring lighting because it will wash out the actual effect.
         * In 3D ambient occlusion is more complicated due top having to calculate normals but in 2D
         * we don't have a concept of depth / corners necessarily.
         */

        var viewport = args.Viewport;
        var mapId = args.MapId;
        var worldBounds = args.WorldBounds;
        var worldAabb = args.WorldAABB; // KS14: for the item and structure lookup
        var worldHandle = args.WorldHandle;
        var color = Color; // KS14: Color.FromHex(_cfgManager.GetCVar(CCVars.AmbientOcclusionColor)) -> cached
        //var color = Color.Red;
        var target = viewport.RenderTarget;
        var aoTargetSize = GetAmbientOcclusionTargetSize(target.Size); // KS14: AO renders at reduced resolution
        var lightScale = aoTargetSize /* KS14: target.Size -> aoTargetSize */ / (Vector2)viewport.Size;
        var scale = viewport.RenderScale / (Vector2.One / lightScale);
        var eye = viewport.Eye!; // KS14
        var maps = _entManager.System<SharedMapSystem>();
        var lookups = _entManager.System<EntityLookupSystem>();
        /* var query = _entManager.System<OccluderSystem>(); */ // KS14: moved to KsDrawOccluders
        var xformSystem = _entManager.System<SharedTransformSystem>();
        var turfSystem = _entManager.System<TurfSystem>();
        var invMatrix = args.Viewport.GetWorldToLocalMatrix();

        var res = GetPassResources(viewport); // KS14: _resources.GetForViewport(...) -> each kind of z-level pass has its own targets

        // KS14 start: the AO is kept in a target larger than the view, anchored to the world, and only redrawn when it
        //      would look different. See AmbientOcclusionOverlay.Klovn.Cache.cs.
        var cached = IsCachedPass;
        var marginPixels = cached ? GetCacheMarginPixels(scale) : 0;
        var cacheSize = aoTargetSize + new Vector2i(marginPixels * 2, marginPixels * 2);

        if (res.AOTarget?.Texture.Size != cacheSize)
        {
            res.AOTarget?.Dispose();
            res.AOTarget = _clyde.CreateRenderTarget(cacheSize, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: "ambient-occlusion-target");
            res.Valid = false;
        }

        if (res.AOBlurBuffer?.Texture.Size != cacheSize)
        {
            res.AOBlurBuffer?.Dispose();
            res.AOBlurBuffer = _clyde.CreateRenderTarget(cacheSize, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: "ambient-occlusion-blur-target");
            res.Valid = false;
        }

        // KS14: the tiles are drawn straight into the stencil below, so no target is needed for them
        /*
        if (res.AOStencilTarget?.Texture.Size != target.Size)
        {
            res.AOStencilTarget?.Dispose();
            res.AOStencilTarget = _clyde.CreateRenderTarget(target.Size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: "ambient-occlusion-stencil-target");
        }
        */

        _cachedGrids.Clear();
        maps.FindGridsIntersecting(mapId, worldBounds, ref _cachedGrids);

        // The area the cache covers, were it drawn now.
        var center = eye.Position.Position + eye.Offset;
        var cacheWorldSize = (Vector2)cacheSize * eye.Zoom / (scale * EyeManager.PixelsPerMeter);
        var cacheBounds = new Box2Rotated(Box2.CenteredAround(center, cacheWorldSize), worldBounds.Rotation, center);
        if (cached && res.Valid)
            cacheBounds = res.Bounds;

        _cachedOccluders.Clear();
        _entManager.System<OccluderSystem>().QueryAabb(_cachedOccluders, mapId, cacheBounds);

        var key = GetCacheKey(mapId, eye, scale, xformSystem);
        if (!cached || IsCacheStale(res, key, center))
        {
            if (cached && res.Valid)
            {
                // The occluders above were queried around the old centre.
                cacheBounds = new Box2Rotated(Box2.CenteredAround(center, cacheWorldSize), worldBounds.Rotation, center);
                _cachedOccluders.Clear();
                _entManager.System<OccluderSystem>().QueryAabb(_cachedOccluders, mapId, cacheBounds);
                key = GetCacheKey(mapId, eye, scale, xformSystem);
            }

            // Draw the texture data to the texture.
            // The lambda that was here is KsDrawOccluders, so no closure is allocated every frame
            _ksWorldHandle = worldHandle;
            _ksViewport = viewport;
            _ksTarget = res.AOTarget;
            _ksMapId = mapId;
            _ksWorldAabb = cacheBounds.CalcBoundingBox();
            _ksScale = scale;
            worldHandle.RenderInRenderTarget(res.AOTarget, _ksDrawOccluders, Color.Transparent);

            // The blur's radius is a fraction of the target's height, so a taller target needs a smaller one.
            var blurScale = aoTargetSize.Y / (float)cacheSize.Y;
            _clyde.BlurRenderTarget(viewport, res.AOTarget, res.AOBlurBuffer, eye, 14f * blurScale);

            DrawSurfaceAmbientOcclusion(worldHandle, viewport, cacheSize, blurScale, scale, lookups);

            res.Valid = true;
            res.Key = key;
            res.Center = center;
            res.Bounds = cacheBounds;
            res.Margin = marginPixels * eye.Zoom.Y / (scale.Y * EyeManager.PixelsPerMeter);
            res.RedrawAt = _timing.RealTime + CacheLifetime;
        }
        // KS14 end

        // KS14 start: the floor is drawn straight into the stencil, as cached rectangles per chunk, saving a
        //      full-resolution target, a pass, and a rectangle per tile per frame
        // Need to do stencilling after blur as it will nuke it.
        // Draw stencil for the grid so we don't draw in space.
        worldHandle.UseShader(_proto.Index(StencilMaskShader).Instance());

        var stencilSystem = _entManager.System<Content.Client._KS14.Light.KsAmbientOcclusionStencilSystem>();
        foreach (var grid in _cachedGrids) // found above
        {
            var (_, _, gridWorldMatrix, gridInvWorldMatrix) = xformSystem.GetWorldPositionRotationMatrixWithInv(grid.Owner);
            worldHandle.SetTransform(gridWorldMatrix);
            stencilSystem.DrawFloor(worldHandle, grid, gridInvWorldMatrix.TransformBox(worldBounds));
        }

        worldHandle.SetTransform(Matrix3x2.Identity);
        // KS14 end

        // KS14: replaced by the block above
        /*
        args.WorldHandle.RenderInRenderTarget(res.AOStencilTarget,
            () =>
            {
                // Don't want lighting affecting it.
                worldHandle.UseShader(_proto.Index(UnshadedShader).Instance());

                _cachedGrids.Clear();
                maps.FindGridsIntersecting(mapId, worldBounds, ref _cachedGrids);
                foreach (var grid in _cachedGrids)
                {
                    var transform = xformSystem.GetWorldMatrix(grid.Owner);
                    var worldToTextureMatrix = Matrix3x2.Multiply(transform, invMatrix);
                    var tiles = maps.GetTilesEnumerator(grid.Owner, grid, worldBounds);
                    worldHandle.SetTransform(worldToTextureMatrix);
                    while (tiles.MoveNext(out var tileRef))
                    {
                        if (turfSystem.IsSpace(tileRef))
                            continue;

                        var bounds = lookups.GetLocalBounds(tileRef, grid.Comp.TileSize);
                        worldHandle.DrawRect(bounds, Color.White);
                    }
                }

            }, Color.Transparent);

        // Draw the stencil texture to depth buffer.
        worldHandle.UseShader(_proto.Index(StencilMaskShader).Instance());
        worldHandle.DrawTextureRect(res.AOStencilTarget!.Texture, worldBounds);
        */

        // Draw the Blurred AO texture finally.
        worldHandle.UseShader(_proto.Index(StencilEqualDrawShader).Instance());
        worldHandle.DrawTextureRect(res.AOTarget!.Texture, res.Bounds /* KS14: worldBounds -> the cached area */, color);
        OfferSurfaceTextures(viewport, res.Bounds); // KS14

        args.WorldHandle.SetTransform(Matrix3x2.Identity);
        args.WorldHandle.UseShader(null);
    }

    // KS14 start: moved out of Draw
    private void KsDrawOccluders()
    {
        var worldHandle = _ksWorldHandle;
        var viewport = _ksViewport;
        var xformSystem = _entManager.System<SharedTransformSystem>();

        worldHandle.UseShader(_proto.Index(UnshadedShader).Instance());
        worldHandle.SetTransform(Matrix3x2.Identity);
        var worldToTargetMatrix = _ksTarget.GetWorldToLocalMatrix(viewport.Eye!, _ksScale);

        foreach (var entry in _cachedOccluders)
        {
            if (_entManager.HasComponent<Content.Client._KS14.Mapping.KsMappingHiddenComponent>(entry.Owner)) // hide mapping occluders with their sprites
                continue;
            DebugTools.Assert(entry.Comp1.Enabled);
            var matrix = xformSystem.GetWorldMatrix(entry.Comp2);
            var localToTargetMatrix = Matrix3x2.Multiply(matrix, worldToTargetMatrix);
            AppendAmbientOcclusionPolygon(worldHandle, entry.Comp1.Polygon, localToTargetMatrix);
        }

        FlushAmbientOcclusionPolygons(worldHandle);

        DrawEntityAmbientOcclusion(worldHandle, _ksMapId, _ksWorldAabb, worldToTargetMatrix, viewport.Eye!.Rotation, xformSystem); // items and structures
    }
    // KS14 end

    protected override void DisposeBehavior()
    {
        _resources.Dispose();
        _lowerLevelResources.Dispose(); // KS14
        _surfaceResources.Dispose(); // KS14
        DisposeCacheResources(); // KS14
        UnsubscribeCVars(); // KS14

        base.DisposeBehavior();
    }

    private void AppendAmbientOcclusionPolygon(
        DrawingHandleWorld worldHandle,
        ReadOnlySpan<Vector2> polygon,
        Matrix3x2 localToTargetMatrix)
    {
        if (polygon.Length < 3)
            return;

        // Keep indices representable as ushort for DrawingHandleBase.DrawPrimitives().
        if (_aoVertices.Count + polygon.Length > ushort.MaxValue)
            FlushAmbientOcclusionPolygons(worldHandle);

        var indexBase = (ushort) _aoVertices.Count;

        for (var i = 0; i < polygon.Length; i++)
        {
            _aoVertices.Add(Vector2.Transform(polygon[i], localToTargetMatrix));
        }

        for (var i = 1; i < polygon.Length - 1; i++)
        {
            _aoIndices.Add(indexBase);
            _aoIndices.Add((ushort) (indexBase + i));
            _aoIndices.Add((ushort) (indexBase + i + 1));
        }
    }

    private void FlushAmbientOcclusionPolygons(DrawingHandleWorld worldHandle)
    {
        if (_aoVertices.Count == 0)
            return;

        worldHandle.DrawPrimitives(
            DrawPrimitiveTopology.TriangleList,
            CollectionsMarshal.AsSpan(_aoIndices),
            CollectionsMarshal.AsSpan(_aoVertices),
            Color.White);

        _aoVertices.Clear();
        _aoIndices.Clear();
    }

    private sealed class CachedResources : IDisposable
    {
        public IRenderTexture? AOTarget;
        public IRenderTexture? AOBlurBuffer;

        // KS14 start: what AOTarget holds, see AmbientOcclusionOverlay.Klovn.Cache.cs
        public bool Valid;
        public CacheKey Key;
        public Vector2 Center;
        public Box2Rotated Bounds;
        public float Margin; // how far, in metres, the view can move from Center
        public TimeSpan RedrawAt;
        // KS14 end

        // Couldn't figure out a way to avoid this so if you can then please do.
        /* public IRenderTexture? AOStencilTarget; */ // KS14: removed, the tiles are drawn straight into the stencil

        public void Dispose()
        {
            AOTarget?.Dispose();
            AOBlurBuffer?.Dispose();
            /* AOStencilTarget?.Dispose(); */ // KS14: removed with the field
        }
    }
}
