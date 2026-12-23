using System.Numerics;
using Content.Client.Graphics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client.Light;

/// <summary>
///     The AO of items resting on placeable surfaces (tables), drawn onto the surface itself.
/// </summary>
/// <remarks>
///     The ordinary AO is drawn below every entity, so a table's sprite hides the AO of what is on it. This builds two
///     textures for <see cref="_KS14.Light.KsSurfaceAmbientOcclusionOverlay"/>, which draws above surfaces and below
///     items: the blurred AO of the items on surfaces, and the surfaces' silhouettes to mask it with. Masking is a
///     shader rather than the stencil, which already holds the grid and FOV masks by then.
///
///     It is redrawn when the ordinary AO is, into targets of its own.
/// </remarks>
public sealed partial class AmbientOcclusionOverlay
{
    // Items are small, so their AO is tighter than a wall's.
    private const float SurfaceBlurMultiplier = 6f;

    private readonly List<SilhouetteDatum> _itemsOnSurfaces = new();
    private readonly List<Box2> _surfaceBounds = new();

    private readonly OverlayResourceCache<SurfaceResources> _surfaceResources = new();

    /// <summary>
    ///     Takes the textures offered for <paramref name="viewport"/> this frame, if there are any. They are handed out
    ///     once, so a viewport this overlay skipped draws nothing stale.
    /// </summary>
    /// <param name="bounds">The area of the world the textures cover.</param>
    public bool TryTakeSurfaceTextures(IClydeViewport viewport, out Texture aoTexture, out Texture maskTexture, out Box2Rotated bounds)
    {
        aoTexture = default!;
        maskTexture = default!;

        var res = _surfaceResources.GetForViewport(viewport, static _ => new SurfaceResources());
        bounds = res.Bounds;
        if (!res.Offered)
            return false;

        res.Offered = false;
        aoTexture = res.AOTarget!.Texture;
        maskTexture = res.MaskTarget!.Texture;
        return true;
    }

    private void OfferSurfaceTextures(IClydeViewport viewport, Box2Rotated bounds)
    {
        var res = _surfaceResources.GetForViewport(viewport, static _ => new SurfaceResources());
        res.Offered = res.HasContent;
        res.Bounds = bounds;
    }

    private void DrawSurfaceAmbientOcclusion(
        DrawingHandleWorld worldHandle,
        IClydeViewport viewport,
        Vector2i size,
        float blurScale,
        Vector2 scale,
        EntityLookupSystem lookupSystem)
    {
        var res = _surfaceResources.GetForViewport(viewport, static _ => new SurfaceResources());
        res.HasContent = false;

        if (_surfaceSilhouettes.Count == 0 || _itemSilhouettes.Count == 0)
            return;

        _surfaceBounds.Clear();
        foreach (var surface in _surfaceSilhouettes)
            _surfaceBounds.Add(lookupSystem.GetWorldAABB(surface.SpriteEntity.Owner));

        _itemsOnSurfaces.Clear();
        foreach (var item in _itemSilhouettes)
        {
            // Drawn before the surface AO, so its AO would be drawn over it (a recharger at SmallObjects, say).
            if (item.SpriteEntity.Comp.DrawDepth < Content.Client._KS14.Light.KsSurfaceAmbientOcclusionOverlay.OverlayZIndex)
                continue;

            foreach (var bounds in _surfaceBounds)
            {
                if (!bounds.Contains(item.WorldPosition))
                    continue;

                _itemsOnSurfaces.Add(item);
                break;
            }
        }

        if (_itemsOnSurfaces.Count == 0)
            return;

        if (res.AOTarget?.Texture.Size != size)
        {
            res.Dispose();
            res.AOTarget = CreateSurfaceTarget(size, "ambient-occlusion-surface-target");
            res.BlurTarget = CreateSurfaceTarget(size, "ambient-occlusion-surface-blur-target");
            res.MaskTarget = CreateSurfaceTarget(size, "ambient-occlusion-surface-mask-target");
        }

        var aoTarget = res.AOTarget;
        var eye = viewport.Eye!;
        var eyeRotation = eye.Rotation;
        var worldToTargetMatrix = aoTarget.GetWorldToLocalMatrix(eye, scale);
        var spriteSystem = _entManager.System<SpriteSystem>();
        var silhouetteShader = _proto.Index(SilhouetteShader).Instance();

        worldHandle.RenderInRenderTarget(aoTarget,
            () =>
            {
                worldHandle.UseShader(silhouetteShader);
                foreach (var item in _itemsOnSurfaces)
                    DrawSilhouette(worldHandle, spriteSystem, item.SpriteEntity, item.WorldPosition, item.WorldRotation, eyeRotation, worldToTargetMatrix);
            }, Color.Transparent);

        _clyde.BlurRenderTarget(viewport, aoTarget, res.BlurTarget!, eye, SurfaceBlurMultiplier * blurScale);

        worldHandle.RenderInRenderTarget(res.MaskTarget!,
            () =>
            {
                worldHandle.UseShader(silhouetteShader);
                foreach (var surface in _surfaceSilhouettes)
                    DrawSilhouette(worldHandle, spriteSystem, surface.SpriteEntity, surface.WorldPosition, surface.WorldRotation, eyeRotation, worldToTargetMatrix);
            }, Color.Transparent);

        worldHandle.SetTransform(Matrix3x2.Identity);
        worldHandle.UseShader(null);
        res.HasContent = true;
    }

    private IRenderTexture CreateSurfaceTarget(Vector2i size, string name)
    {
        return _clyde.CreateRenderTarget(size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: name);
    }

    /// <summary>
    ///     A viewport's table AO, kept as long as the ordinary AO is.
    /// </summary>
    private sealed class SurfaceResources : IDisposable
    {
        public IRenderTexture? AOTarget;
        public IRenderTexture? BlurTarget;
        public IRenderTexture? MaskTarget;
        public Box2Rotated Bounds;
        public bool HasContent;
        public bool Offered;

        public void Dispose()
        {
            AOTarget?.Dispose();
            BlurTarget?.Dispose();
            MaskTarget?.Dispose();
        }
    }
}
