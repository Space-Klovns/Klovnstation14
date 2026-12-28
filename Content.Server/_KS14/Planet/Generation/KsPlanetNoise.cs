using Robust.Shared.Noise;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     A planet's own copy of a noise, seeded for it, sampled by array index. Near the edges of a wrapping planet it
///         blends in the noise from past the opposite edge, so that the value carries on smoothly across the seam.
/// </summary>
/// <remarks>
///     Sampling only reads the noise, so once made it can be shared by any number of region workers at once.
/// </remarks>
public sealed class KsPlanetNoise
{
    private readonly FastNoiseLite _noise;
    private readonly int _width;
    private readonly int _height;
    private readonly int _blend;

    public KsPlanetNoise(
        FastNoiseLite source,
        int seed,
        int width,
        int height,
        bool wrap,
        int blend,
        ISerializationManager serialization)
    {
        _noise = serialization.CreateCopy(source, notNullableOverride: true);
        _noise.SetSeed(_noise.GetSeed() + seed);
        // Recalculates the fractal bounding the copy doesn't carry over.
        _noise.SetFractalOctaves(_noise.GetFractalOctaves());

        _width = width;
        _height = height;
        _blend = wrap ? Math.Clamp(blend, 0, Math.Min(width, height) / 2) : 0;
    }

    /// <summary>
    ///     The noise at an array index, x from 0 up to the width and y up to the height.
    /// </summary>
    public float Sample(int x, int y)
    {
        var value = _noise.GetNoise(x, y);

        if (_blend == 0)
            return value;

        var blendX = x >= _width - _blend;
        var blendY = y >= _height - _blend;

        if (!blendX && !blendY)
            return value;

        // Fade towards the noise one planet-width back, which at the edge is exactly the noise at the start of the
        // planet. Blending lowers the contrast a little inside the band; nowhere else is touched.
        var tx = blendX ? (x - (_width - _blend) + 0.5f) / _blend : 0f;
        var ty = blendY ? (y - (_height - _blend) + 0.5f) / _blend : 0f;

        var east = blendX ? _noise.GetNoise(x - _width, y) : 0f;
        var north = blendY ? _noise.GetNoise(x, y - _height) : 0f;
        var northEast = blendX && blendY ? _noise.GetNoise(x - _width, y - _height) : 0f;

        return value * (1f - tx) * (1f - ty)
               + east * tx * (1f - ty)
               + north * (1f - tx) * ty
               + northEast * tx * ty;
    }

    /// <summary>
    ///     The noise at a point inside the planet, in array units, for things finer than a tile such as decals.
    ///         Not blended, since a decal off by a little at the seam can't be seen.
    /// </summary>
    public float SampleRaw(float x, float y)
    {
        return _noise.GetNoise(x, y);
    }
}
