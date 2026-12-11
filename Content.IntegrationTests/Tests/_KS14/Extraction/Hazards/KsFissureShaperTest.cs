using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The outline of a fissure, drawn without a server: across the whole rectangle, in one piece, within its widths,
///         narrow at both ends, and the same for the same seed.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFissureShaper))]
public sealed class KsFissureShaperTest
{
    private const int Seeds = 300;

    // Tall enough that a fissure starting in the middle never wanders to the top or bottom in its length.
    private const int ColumnMin = 3;
    private const int ColumnMax = 17;
    private const int RowMin = -5;
    private const int RowMax = 34;

    private static KsRaidZoneBreaches Settings(int minWidth, int maxWidth, float largeChance = 0f, int largeMaxWidth = 5, float ragged = 0f)
    {
        return new KsRaidZoneBreaches
        {
            Shape = KsRaidBreachShape.Fissure,
            FissureMinWidth = minWidth,
            FissureMaxWidth = maxWidth,
            Meander = 0.5f,
            LargeChance = largeChance,
            LargeMaxWidth = largeMaxWidth,
            Ragged = ragged,
        };
    }

    private static List<KsFissureSpan> Shape(KsRaidZoneBreaches settings, int seed)
    {
        return KsFissureShaper.Shape(ColumnMin, ColumnMax, RowMin, RowMax, settings, new System.Random(seed));
    }

    private static HashSet<Vector2i> TilesOf(List<KsFissureSpan> spans)
    {
        var tiles = new HashSet<Vector2i>();
        foreach (var span in spans)
        {
            for (var row = span.Low; row <= span.High; row++)
            {
                tiles.Add(new Vector2i(span.Column, row));
            }
        }

        return tiles;
    }

    private static bool IsConnected(HashSet<Vector2i> tiles)
    {
        var seen = new HashSet<Vector2i> { tiles.First() };
        var queue = new Queue<Vector2i>(seen);
        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
            {
                var next = tile + offset;
                if (tiles.Contains(next) && seen.Add(next))
                    queue.Enqueue(next);
            }
        }

        return seen.Count == tiles.Count;
    }

    [Test]
    public void AFissureCrossesTheWholeRectangleInOnePiece()
    {
        var settings = Settings(1, 3, largeChance: 0.5f);
        for (var seed = 0; seed < Seeds; seed++)
        {
            var spans = Shape(settings, seed);
            Assert.Multiple(() =>
            {
                Assert.That(spans.Select(span => span.Column), Is.EqualTo(Enumerable.Range(ColumnMin, ColumnMax - ColumnMin + 1)), $"seed {seed}: one span a column, end to end");
                Assert.That(spans.All(span => span.Low >= RowMin && span.High <= RowMax && span.Low <= span.High), Is.True, $"seed {seed}: inside the rows");
                Assert.That(IsConnected(TilesOf(spans)), Is.True, $"seed {seed}: four-way connected");
            });
        }
    }

    [Test]
    public void WidthsStayWithinBoundsAndBothEndsAreOneTile()
    {
        const int minWidth = 2;
        const int maxWidth = 3;
        var settings = Settings(minWidth, maxWidth);
        var sawMax = false;
        var sawMeander = false;
        for (var seed = 0; seed < Seeds; seed++)
        {
            var spans = Shape(settings, seed);
            sawMax |= spans.Any(span => span.Width >= maxWidth);
            sawMeander |= spans.Select(span => span.Low).Distinct().Count() > 3;

            Assert.Multiple(() =>
            {
                Assert.That(spans[0].Width, Is.EqualTo(1), $"seed {seed}: the first end tapers to one tile");
                Assert.That(spans[^1].Width, Is.EqualTo(1), $"seed {seed}: the last end tapers to one tile");

                // Away from the ends, never narrower than the least; a step aside while narrow may reach one row more.
                for (var index = 1; index < spans.Count - 1; index++)
                {
                    var taper = System.Math.Min(index, spans.Count - 1 - index) + 1;
                    Assert.That(spans[index].Width, Is.InRange(System.Math.Min(minWidth, taper), maxWidth + 1), $"seed {seed}: column {spans[index].Column}");
                }
            });
        }

        Assert.That(sawMax, Is.True, "the width reaches its most");
        Assert.That(sawMeander, Is.True, "fissures wander");
    }

    [Test]
    public void ALargeFissureIsWiderThanTheUsualMost()
    {
        const int maxWidth = 2;
        const int largeMaxWidth = 6;
        var usual = Settings(1, maxWidth);
        var large = Settings(1, maxWidth, largeChance: 1f, largeMaxWidth: largeMaxWidth);

        var widestUsual = 0;
        var widestLarge = 0;
        for (var seed = 0; seed < Seeds; seed++)
        {
            widestUsual = System.Math.Max(widestUsual, Shape(usual, seed).Max(span => span.Width));
            widestLarge = System.Math.Max(widestLarge, Shape(large, seed).Max(span => span.Width));
        }

        Assert.Multiple(() =>
        {
            Assert.That(widestUsual, Is.LessThanOrEqualTo(maxWidth + 1), "never past the usual most");
            Assert.That(widestLarge, Is.GreaterThan(maxWidth + 1), "a large one goes past it");
            Assert.That(widestLarge, Is.LessThanOrEqualTo(largeMaxWidth + 1), "but not past the large most");
        });
    }

    /// <summary>
    ///     Across a small room (four to eight tiles long, three to six rows), the fissure is no straight-sided slot: the
    ///         spans between its tapered ends do not all cover the same rows, and over many seeds both sides get notched.
    /// </summary>
    [Test]
    public void AShortFissureIsNoRectangle()
    {
        var settings = Settings(1, 3, largeChance: 0.25f, ragged: 0.5f);
        settings.Meander = 0.35f;
        var drawn = 0;
        var plain = 0;
        var bothSides = 0;
        for (var length = 4; length <= 8; length++)
        {
            for (var height = 3; height <= 6; height++)
            {
                for (var seed = 0; seed < 100; seed++)
                {
                    var spans = KsFissureShaper.Shape(0, length - 1, 0, height - 1, settings, new System.Random(seed));
                    var middle = spans.GetRange(1, spans.Count - 2);
                    drawn++;
                    if (middle.Select(span => (span.Low, span.High)).Distinct().Count() == 1)
                        plain++;

                    if (middle.Select(span => span.Low).Distinct().Count() > 1 && middle.Select(span => span.High).Distinct().Count() > 1)
                        bothSides++;
                }
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(plain, Is.Zero, $"{plain} of {drawn} short fissures are a slot with tapered ends");
            Assert.That(bothSides, Is.GreaterThan(drawn / 2), $"only {bothSides} of {drawn} short fissures are ragged on both sides");
        });
    }

    [Test]
    public void TheSameSeedDrawsTheSameFissure()
    {
        var settings = Settings(1, 3, largeChance: 0.5f);
        var distinct = new HashSet<string>();
        for (var seed = 0; seed < 20; seed++)
        {
            var first = Shape(settings, seed);
            var second = Shape(settings, seed);
            Assert.That(second, Is.EqualTo(first), $"seed {seed}");
            distinct.Add(string.Join(";", first));
        }

        Assert.That(distinct, Has.Count.GreaterThan(10), "different seeds draw different fissures");
    }
}
