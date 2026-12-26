using System.Numerics;

namespace Content.Client._KS14.Emissive;

/// <summary>
///     The engine's blur (<c>IClyde.BlurRenderTarget</c>) as a single kernel per direction, so two passes do what it does
///         in six: it blurs three times over, each time five taps wide, and blurs in a row add up to one wider one.
/// </summary>
/// <param name="CentreWeight">Weight of the texel itself.</param>
/// <param name="TapOffsets">How far to each side, in texels, each pair of taps is. Between texels, to read two at once.</param>
/// <param name="TapWeights">Weight of each tap of a pair.</param>
public readonly record struct KsBloomBlurKernel(float CentreWeight, Vector4 TapOffsets, Vector4 TapWeights)
{
    /// <summary>
    ///     The furthest texel <c>emissive_bloom_blur.swsl</c> can read: four taps to a side, two texels each.
    /// </summary>
    public const int MaxReach = 8;

    /// <param name="factor">The engine blur's radius factor, in texels of the target.</param>
    /// <returns>False if the blur is too wide for one kernel; use the engine's.</returns>
    public static bool TryCreate(float factor, out KsBloomBlurKernel kernel)
    {
        kernel = default;
        if (GetTexelWeights(factor) is not { } weights)
            return false;

        var offsets = new float[MaxReach / 2];
        var tapWeights = new float[MaxReach / 2];
        for (var i = 0; i < offsets.Length; i++)
        {
            var near = weights[i * 2 + 1];
            var far = weights[i * 2 + 2];
            tapWeights[i] = near + far;
            if (tapWeights[i] > 0f)
                offsets[i] = i * 2 + 1 + far / tapWeights[i];
        }

        kernel = new KsBloomBlurKernel(weights[0],
            new Vector4(offsets[0], offsets[1], offsets[2], offsets[3]),
            new Vector4(tapWeights[0], tapWeights[1], tapWeights[2], tapWeights[3]));
        return true;
    }

    /// <summary>
    ///     The weight of the texel each distance away, or null if the blur reaches past <see cref="MaxReach"/>.
    /// </summary>
    public static float[]? GetTexelWeights(float factor)
    {
        // Both sides, the centre in the middle.
        var weights = new float[MaxReach * 2 + 1];
        weights[MaxReach] = 1f;
        var reach = 0;
        for (var iteration = 3; iteration > 0; iteration--)
        {
            // The target isn't filtered in the engine's blur, so each tap reads the whole texel it lands in.
            var radius = (iteration + 1) * factor;
            var near = (int)MathF.Floor(radius + 0.5f);
            var far = (int)MathF.Floor(radius * 2f + 0.5f);
            reach += far;
            if (reach > MaxReach)
                return null;

            var blurred = new float[weights.Length];
            for (var i = 0; i < weights.Length; i++)
            {
                if (weights[i] == 0f)
                    continue;

                blurred[i] += weights[i] * 0.375f;
                blurred[i - near] += weights[i] * 0.25f;
                blurred[i + near] += weights[i] * 0.25f;
                blurred[i - far] += weights[i] * 0.0625f;
                blurred[i + far] += weights[i] * 0.0625f;
            }

            weights = blurred;
        }

        var side = new float[MaxReach + 1];
        Array.Copy(weights, MaxReach, side, 0, side.Length);
        return side;
    }
}
