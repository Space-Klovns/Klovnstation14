using System;
using Content.Client._KS14.Emissive;

namespace Content.IntegrationTests.Tests._KS14.Emissive;

/// <summary>
///     The two-pass bloom blur must weigh texels as the engine's three blurs in a row do.
/// </summary>
[TestFixture]
[TestOf(typeof(KsBloomBlurKernel))]
public sealed class KsBloomBlurKernelTest
{
    private const int Size = 41;
    private const int Centre = Size / 2;

    [Test]
    public void MatchesTheEngine([Values(0.2f, 0.36f, 0.43f)] float factor)
    {
        // The engine's blur of a single lit texel: three times over, five taps each, reading whole texels.
        var engine = new float[Size];
        engine[Centre] = 1f;
        for (var iteration = 3; iteration > 0; iteration--)
        {
            var radius = (iteration + 1) * factor;
            var source = engine;
            engine = new float[Size];
            for (var i = 0; i < Size; i++)
            {
                float Read(float offset) => source[Math.Clamp((int)MathF.Floor(i + 0.5f + offset), 0, Size - 1)];

                engine[i] = Read(0f) * 0.375f
                    + (Read(radius) + Read(-radius)) * 0.25f
                    + (Read(radius * 2f) + Read(-radius * 2f)) * 0.0625f;
            }
        }

        Assert.That(KsBloomBlurKernel.TryCreate(factor, out var kernel), Is.True);

        float[] offsets = [kernel.TapOffsets.X, kernel.TapOffsets.Y, kernel.TapOffsets.Z, kernel.TapOffsets.W];
        float[] weights = [kernel.TapWeights.X, kernel.TapWeights.Y, kernel.TapWeights.Z, kernel.TapWeights.W];
        var total = 0f;
        for (var i = 0; i < Size; i++)
        {
            // What linear filtering reads that many texels from the lit one.
            float Read(float offset) => MathF.Max(0f, 1f - MathF.Abs(i + offset - Centre));

            var value = Read(0f) * kernel.CentreWeight;
            for (var tap = 0; tap < offsets.Length; tap++)
                value += (Read(offsets[tap]) + Read(-offsets[tap])) * weights[tap];

            total += value;
            Assert.That(value, Is.EqualTo(engine[i]).Within(1e-5f), $"texel {i - Centre}");
        }

        Assert.That(total, Is.EqualTo(1f).Within(1e-5f));
    }

    [Test]
    public void TooWideForOneKernel()
    {
        Assert.That(KsBloomBlurKernel.TryCreate(0.6f, out _), Is.False);
    }
}
