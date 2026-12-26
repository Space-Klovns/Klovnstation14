using System.Numerics;
using Content.Client._KS14.Light;
using Content.Client._KS14.ZLevel;
using Content.Client.Graphics;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map;

namespace Content.Client.Light;

/// <summary>
///     When the cached AO has to be redrawn. Mobs cast none, so what it shows rarely changes: it is drawn around the view
///         with a margin and reused as the view moves over it.
/// </summary>
/// <remarks>
///     Redrawn at once when the view leaves the margin, or zoom, rotation, a grid, an occluder (a door) or a caster's
///         place changes. Anything else, a sprite changing its look, shows after <see cref="CacheLifetime"/> at most.
///
///     Only the viewer's own pass is cached. Lower z-levels and z-level captures go through the same viewport, each with
///         a map of its own, so they are redrawn every time into targets of their own (<see cref="GetPassResources"/>)
///         and never touch what the viewer's pass keeps.
/// </remarks>
public sealed partial class AmbientOcclusionOverlay
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(0.1);

    // How far the view can move before the cache no longer covers it, in metres at a zoom of 1. A fixed number of pixels
    //      rather than metres, so the targets aren't recreated on every frame of a zoom.
    private const float CacheMargin = 1f;

    // Z-level captures of any map, drawn before the viewer's own pass through the same viewport.
    private readonly OverlayResourceCache<CachedResources> _captureResources = new();
    private readonly OverlayResourceCache<SurfaceResources> _lowerLevelSurfaceResources = new();
    private readonly OverlayResourceCache<SurfaceResources> _captureSurfaceResources = new();

    /// <summary>
    ///     Whether the pass being drawn is the viewer's own, whose AO is kept between frames.
    /// </summary>
    private static bool IsCachedPass => !KsZLevelRenderPass.LowerLevel && !KsZLevelRenderPass.Capture;

    private static int GetCacheMarginPixels(Vector2 scale)
    {
        return (int)MathF.Ceiling(CacheMargin * EyeManager.PixelsPerMeter * scale.Y);
    }

    /// <summary>
    ///     The viewport's targets for the kind of pass being drawn.
    /// </summary>
    private CachedResources GetPassResources(IClydeViewport viewport)
    {
        var cache = KsZLevelRenderPass.LowerLevel
            ? _lowerLevelResources
            : KsZLevelRenderPass.Capture ? _captureResources : _resources;
        return cache.GetForViewport(viewport, static _ => new CachedResources());
    }

    /// <inheritdoc cref="GetPassResources"/>
    private SurfaceResources GetPassSurfaceResources(IClydeViewport viewport)
    {
        var cache = KsZLevelRenderPass.LowerLevel
            ? _lowerLevelSurfaceResources
            : KsZLevelRenderPass.Capture ? _captureSurfaceResources : _surfaceResources;
        return cache.GetForViewport(viewport, static _ => new SurfaceResources());
    }

    private void DisposeCacheResources()
    {
        _captureResources.Dispose();
        _lowerLevelSurfaceResources.Dispose();
        _captureSurfaceResources.Dispose();
    }

    /// <summary>
    ///     Everything compared to tell whether the cache still holds. Reads the occluders and grids already gathered.
    /// </summary>
    private CacheKey GetCacheKey(MapId mapId, IEye eye, Vector2 scale, SharedTransformSystem transformSystem)
    {
        var occluders = 0;
        foreach (var occluder in _cachedOccluders)
        {
            occluders = unchecked(occluders + occluder.Owner.GetHashCode() * 397 + 1); // independent of the tree's order
        }

        var grids = 0;
        foreach (var grid in _cachedGrids)
        {
            grids = unchecked(grids + HashCode.Combine(grid.Owner, transformSystem.GetWorldMatrix(grid.Owner)));
        }

        return new CacheKey(
            mapId,
            eye.Zoom,
            eye.Rotation,
            scale,
            _drawEntities,
            _entManager.System<KsAmbientOcclusionCasterSystem>().Version,
            occluders,
            grids);
    }

    private bool IsCacheStale(CachedResources res, CacheKey key, Vector2 center)
    {
        return !res.Valid
               || _timing.RealTime >= res.RedrawAt
               || (center - res.Center).LengthSquared() > res.Margin * res.Margin
               || res.Key != key;
    }

    private readonly record struct CacheKey(
        MapId MapId,
        Vector2 Zoom,
        Angle Rotation,
        Vector2 Scale,
        bool DrawEntities,
        uint CasterVersion,
        int Occluders,
        int Grids);
}
