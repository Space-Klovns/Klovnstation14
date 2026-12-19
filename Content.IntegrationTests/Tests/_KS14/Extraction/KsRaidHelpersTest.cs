#nullable enable
using System;
using System.Collections.Generic;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The shared raid helpers are plain code: each is checked against the loop or expression it was copied from, so
///         adopting one cannot change a draw.
/// </summary>
[TestFixture]
public sealed class KsRaidHelpersTest
{
    private sealed class Settings : KsRaidPerGroupSettings;

    [Test]
    public void DistancesAreManhattanAndChebyshev()
    {
        var first = new Vector2i(-2, 5);
        var second = new Vector2i(3, 1);
        Assert.Multiple(() =>
        {
            Assert.That(KsTileMath.Manhattan(first, second), Is.EqualTo(9), "Manhattan");
            Assert.That(KsTileMath.Chebyshev(first, second), Is.EqualTo(5), "Chebyshev");
            Assert.That(KsTileMath.Chebyshev(second, first), Is.EqualTo(5), "Chebyshev is symmetric");
            Assert.That(KsTileMath.Manhattan(first, first), Is.EqualTo(0));
        });
    }

    [Test]
    public void FacingAngleIsTheDirectionPlusAQuarterTurn()
    {
        var south = KsTileMath.FacingAngle(new Vector2i(0, -1));
        var east = KsTileMath.FacingAngle(new Vector2i(1, 0));
        Assert.Multiple(() =>
        {
            Assert.That(Angle.ShortestDistance(south, Angle.Zero).Degrees, Is.Zero.Within(1e-9), "south faces rotation zero");
            Assert.That(Angle.ShortestDistance(east, Angle.FromDegrees(90)).Degrees, Is.Zero.Within(1e-9), "east is a quarter turn");
        });
    }

    [Test]
    public void PickWeightedMatchesTheOldLoopForTheSameRolls()
    {
        var weights = new List<float> { 1f, 0.5f, 2.25f, 0.1f };
        var total = 0f;
        foreach (var weight in weights)
            total += weight;

        var random = new Random(1234);
        var oldRandom = new Random(1234);
        for (var attempt = 0; attempt < 500; attempt++)
        {
            var picked = KsRaidRandom.PickWeighted(weights, weight => weight, total, random.NextDouble());

            var pick = (float) oldRandom.NextDouble() * total;
            var expected = weights[^1];
            foreach (var weight in weights)
            {
                pick -= weight;
                if (pick >= 0f)
                    continue;
                expected = weight;
                break;
            }

            Assert.That(picked, Is.EqualTo(expected), $"attempt {attempt}");
        }

        Assert.That(KsRaidRandom.PickWeighted(weights, weight => weight, total, 0.9999999999), Is.EqualTo(weights[^1]));
        Assert.That(KsRaidRandom.PickWeighted(weights, weight => weight, total, 0d), Is.EqualTo(weights[0]));

        var even = new List<string> { "first", "second" };
        Assert.That(KsRaidRandom.PickWeighted(even, _ => 1f, 2f, 0.5d), Is.EqualTo("second"), "a roll on a boundary falls to the next entry");
    }

    [Test]
    public void PerGroupRollMatchesTheOldExpressionAndTakesTheSameDraws()
    {
        foreach (var (min, max) in new[] { (2, 5), (3, 3), (4, 1), (0, 0) })
        {
            var settings = new Settings { MinPerGroup = min, MaxPerGroup = max };
            var random = new Random(77);
            var oldRandom = new Random(77);
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var expected = oldRandom.Next(min, Math.Max(min, max) + 1);
                Assert.That(settings.Roll(random), Is.EqualTo(expected), $"{min}..{max} attempt {attempt}");
            }

            Assert.That(random.Next(), Is.EqualTo(oldRandom.Next()), "the streams stay in step");
        }
    }

    [TestCase(0.0, 0, 0)]
    [TestCase(-5.0, 0, 0)]
    [TestCase(0.2, 0, 1)]
    [TestCase(59.0, 0, 59)]
    [TestCase(59.01, 1, 0)]
    [TestCase(125.5, 2, 6)]
    public void SplitTimeRoundsUpAndFloorsAtNothing(double seconds, int minutes, int rest)
    {
        Assert.That(KsRaidTime.SplitTime(TimeSpan.FromSeconds(seconds)), Is.EqualTo((minutes, rest)));
    }
}
