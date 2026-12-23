using System.Numerics;
using Content.Client._KS14.Light;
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
/// </remarks>
public sealed partial class AmbientOcclusionOverlay
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(0.1);

    // How far the view can move before the cache no longer covers it, in metres.
    private const float CacheMargin = 1f;

    private static int GetCacheMarginPixels(Vector2 scale, IEye eye)
    {
        return (int)MathF.Ceiling(CacheMargin * EyeManager.PixelsPerMeter * scale.Y / eye.Zoom.Y);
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
               || (center - res.Center).LengthSquared() > CacheMargin * CacheMargin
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
