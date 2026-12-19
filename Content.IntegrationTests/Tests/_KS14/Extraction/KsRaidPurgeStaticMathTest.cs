#nullable enable
using System.Collections.Generic;
using Content.Client._KS14.Extraction.Purge;
using Content.Shared._KS14.Extraction.Purge;
using NUnit.Framework;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The purge's screen static as a pure function: it fades between strengths over the fade time instead of
///         jumping, and its vibration stays within the jitter fraction and is the same for the same time.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPurgeStaticMath))]
public sealed class KsRaidPurgeStaticMathTest
{
    private static readonly TimeSpan FadeTime = TimeSpan.FromSeconds(2);

    [Test]
    public void FadeMovesInALineFromPreviousToTarget()
    {
        Assert.That(KsRaidPurgeStaticMath.Fade(0.2f, 1f, TimeSpan.Zero, FadeTime), Is.EqualTo(0.2f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.Fade(0.2f, 1f, FadeTime / 2, FadeTime), Is.EqualTo(0.6f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.Fade(0.2f, 1f, FadeTime * 3, FadeTime), Is.EqualTo(1f));
        Assert.That(KsRaidPurgeStaticMath.Fade(1f, 0f, FadeTime / 4, FadeTime), Is.EqualTo(0.75f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.Fade(0.2f, 1f, TimeSpan.FromSeconds(0.1), TimeSpan.Zero), Is.EqualTo(1f));
    }

    [Test]
    public void StageStrengthFadesInFromTheStageBeforeAndOutAtTheEnd()
    {
        var stages = new List<KsRaidPurgeStage>
        {
            new() { Remaining = TimeSpan.FromSeconds(30), StaticIntensity = 0.1f },
            new() { Remaining = TimeSpan.FromSeconds(10), StaticIntensity = 0.5f },
        };

        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(40)), Is.EqualTo(0f));
        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(30)), Is.EqualTo(0f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(29)), Is.EqualTo(0.05f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(20)), Is.EqualTo(0.1f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(9)), Is.EqualTo(0.3f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(1)), Is.EqualTo(0.5f));
        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(-1)), Is.EqualTo(0.25f).Within(1e-5f));
        Assert.That(KsRaidPurgeStaticMath.StageStrength(stages, FadeTime, TimeSpan.FromSeconds(-5)), Is.EqualTo(0f));
    }

    [Test]
    public void JitterStaysWithinTheFractionAndRepeatsForTheSameTime()
    {
        const float jitter = 0.25f;
        float lowest = float.MaxValue, highest = float.MinValue;
        for (var step = 0; step < 20000; step++)
        {
            var time = TimeSpan.FromSeconds(step * 0.0137);
            var factor = KsRaidPurgeStaticMath.JitterFactor(time, jitter);
            Assert.That(factor, Is.InRange(1f - jitter, 1f + jitter));
            Assert.That(KsRaidPurgeStaticMath.JitterFactor(time, jitter), Is.EqualTo(factor));
            lowest = MathF.Min(lowest, factor);
            highest = MathF.Max(highest, factor);
        }

        // It actually moves, and does not sit at the edges.
        Assert.That(highest - lowest, Is.GreaterThan(jitter));
        Assert.That(KsRaidPurgeStaticMath.JitterFactor(TimeSpan.FromSeconds(3), 0f), Is.EqualTo(1f));
    }
}
