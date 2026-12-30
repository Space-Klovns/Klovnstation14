using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Windows.Materials;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     What the tgui controls work out before they show anything, which needs no client: borders, times, sizes, points, fades
///         and colours.
/// </summary>
[TestOf(typeof(KsTguiFitText))]
public sealed class KsTguiControlPureTest
{
    [Test]
    public void RestrictedInputBorderAndValidityRules()
    {
        Assert.That(KsTguiRestrictedInput.BorderFor(focused: false, invalid: false), Is.EqualTo(KsTguiRestrictedInput.BorderIdle));
        Assert.That(KsTguiRestrictedInput.BorderFor(focused: true, invalid: false), Is.EqualTo(KsTguiRestrictedInput.BorderFocused));
        Assert.That(KsTguiRestrictedInput.BorderFocused, Is.Not.EqualTo(KsTguiRestrictedInput.BorderIdle));
        Assert.That(KsTguiRestrictedInput.BorderFor(focused: true, invalid: true), Is.EqualTo(KsTguiRestrictedInput.BorderInvalid), "Red focused too.");
        Assert.That(KsTguiRestrictedInput.BorderFor(focused: false, invalid: true), Is.EqualTo(KsTguiRestrictedInput.BorderInvalid));

        Assert.That(KsTguiRestrictedInput.IsValidNumber(5f, 0f, 10f, allowFloats: false));
        Assert.That(KsTguiRestrictedInput.IsValidNumber(11f, 0f, 10f, allowFloats: false), Is.False);
        Assert.That(KsTguiRestrictedInput.IsValidNumber(-1f, 0f, 10f, allowFloats: false), Is.False);
        Assert.That(KsTguiRestrictedInput.IsValidNumber(2.5f, 0f, 10f, allowFloats: false), Is.False, "Off the whole step.");
        Assert.That(KsTguiRestrictedInput.IsValidNumber(2.5f, 0f, 10f, allowFloats: true));
        Assert.That(KsTguiRestrictedInput.IsValidNumber(1.5f, 0.5f, 10f, allowFloats: false), Is.True, "Steps count from the minimum.");
    }

    [TestCase(0.0, "00:00:00")]
    [TestCase(1.0, "00:00:01")]
    [TestCase(0.9, "00:00:00")]
    [TestCase(61.0, "00:01:01")]
    [TestCase(3661.0, "01:01:01")]
    [TestCase(-5.0, "00:00:00")]
    public void TimeDisplayDefaultFormat(double seconds, string expected)
    {
        Assert.That(KsTguiTimeDisplay.FormatTime(TimeSpan.FromSeconds(seconds)), Is.EqualTo(expected));
    }

    [TestCase(3661.0, "1h1m1s")]
    [TestCase(60.0, "1m")]
    [TestCase(3.0, "3s")]
    [TestCase(0.0, "")]
    [TestCase(-5.0, "")]
    public void TimeDisplayShortFormat(double seconds, string expected)
    {
        Assert.That(KsTguiTimeDisplay.FormatTime(TimeSpan.FromSeconds(seconds), shortFormat: true), Is.EqualTo(expected));
    }

    [Test]
    public void BlinkFollowsTgui()
    {
        // Visible for the first interval + time, then hidden for `time` out of every period.
        var second = TimeSpan.FromSeconds(1);
        Assert.That(KsTguiBlink.IsHidden(TimeSpan.FromSeconds(0), second, second), Is.False);
        Assert.That(KsTguiBlink.IsHidden(TimeSpan.FromSeconds(1.5), second, second), Is.False, "The first timer fires after 2 seconds.");
        Assert.That(KsTguiBlink.IsHidden(TimeSpan.FromSeconds(2.5), second, second), Is.True);
        Assert.That(KsTguiBlink.IsHidden(TimeSpan.FromSeconds(3.5), second, second), Is.False);
        Assert.That(KsTguiBlink.IsHidden(TimeSpan.FromSeconds(4.5), second, second), Is.True);

        // Visible 200ms, hidden 100ms: period 0.3.
        var visible = TimeSpan.FromMilliseconds(200);
        var hidden = TimeSpan.FromMilliseconds(100);
        Assert.That(KsTguiBlink.IsHidden(TimeSpan.FromSeconds(0.35), visible, hidden), Is.True);
        Assert.That(KsTguiBlink.IsHidden(TimeSpan.FromSeconds(0.45), visible, hidden), Is.False);
    }

    [TestCase(10, 100, 20, 5, 11)]
    [TestCase(10, 100, 20, 0, 10)]
    [TestCase(3, 100, 50, 5, 34)]
    [TestCase(3, 100, 50, 1, 34)]
    [TestCase(0, 100, 50, 5, 50)]
    [TestCase(10, 100, 0, 5, 0)]
    [TestCase(6, 100, 12, 5, 12)]
    public void FitTextSearchMatchesTgui(int widthPerSize, float maxWidth, float maxFontSize, float acceptable, int expected)
    {
        // Expected values were run through tgui-core's FitText.resize loop.
        var size = KsTguiFitText.Fit(fontSize => (float)(widthPerSize * fontSize), maxWidth, maxFontSize, acceptable);
        Assert.That(size, Is.EqualTo(expected));
    }

    [Test]
    public void ChartLinePointsScaleToTheDataAndFlip()
    {
        var data = new[] { new Vector2(0f, 0f), new Vector2(10f, 5f), new Vector2(20f, 10f) };

        var points = KsTguiChartLine.ComputePoints(data, new Vector2(100f, 50f), null, null, 2f);

        // Three data points, then the four that close the polygon off the box.
        Assert.That(points, Has.Count.EqualTo(7));
        Assert.That(points[0], Is.EqualTo(new Vector2(0f, 50f)), "The lowest value is at the bottom.");
        Assert.That(points[1], Is.EqualTo(new Vector2(50f, 25f)));
        Assert.That(points[2], Is.EqualTo(new Vector2(100f, 0f)));
        Assert.That(points[3], Is.EqualTo(new Vector2(102f, 0f)));
        Assert.That(points[4], Is.EqualTo(new Vector2(102f, 52f)));
        Assert.That(points[5], Is.EqualTo(new Vector2(-2f, 52f)));
        Assert.That(points[6], Is.EqualTo(new Vector2(-2f, 50f)));

        // A range wider than the data leaves room, and a flat axis is not a number.
        var ranged = KsTguiChartLine.ComputePoints(data, new Vector2(100f, 50f), (0f, 40f), (0f, 20f), 2f);
        Assert.That(ranged[2], Is.EqualTo(new Vector2(50f, 25f)));

        var flat = KsTguiChartLine.ComputePoints(new[] { new Vector2(1f, 3f), new Vector2(2f, 3f) }, new Vector2(100f, 50f), null, null, 2f);
        Assert.That(float.IsFinite(flat[0].Y), Is.False);

        Assert.That(KsTguiChartLine.ComputePoints(new List<Vector2>(), new Vector2(100f, 50f), null, null, 2f), Is.Empty);
    }

    [TestCase(12, 9, 1f)]
    [TestCase(16, 12, 1f)]
    [TestCase(14, 21, 0.5f)]
    [TestCase(18, 27, 0.5f)]
    [TestCase(13, 39, 0.25f)]
    [TestCase(15, 45, 0.25f)]
    public void EverySizeIsExact(int pixels, int points, float factor)
    {
        var (actualPoints, actualFactor) = KsTguiFonts.Quantize(pixels);

        Assert.That(actualPoints, Is.EqualTo(points));
        Assert.That(actualFactor, Is.EqualTo(factor));

        // Points at 96 DPI are three quarters of a pixel, drawn at the factor of the DPI.
        Assert.That((float)actualPoints * actualFactor * 96f / 72f, Is.EqualTo((float)pixels).Within(0.0001f));
    }

    [Test]
    public void CostColoursFollowWhatTheMachineHas()
    {
        Assert.Multiple(() =>
        {
            Assert.That(KsTguiMaterialCostSequence.AmountColor(100, 200), Is.EqualTo(KsTguiMaterialCostSequence.Plenty));
            Assert.That(KsTguiMaterialCostSequence.AmountColor(100, 199), Is.EqualTo(KsTguiMaterialCostSequence.OnlyOnce));
            Assert.That(KsTguiMaterialCostSequence.AmountColor(100, 100), Is.EqualTo(KsTguiMaterialCostSequence.OnlyOnce));
            Assert.That(KsTguiMaterialCostSequence.AmountColor(100, 99), Is.EqualTo(KsTguiMaterialCostSequence.NotEnough));
        });
    }

    /// <summary>
    ///     Layout can put a bar half a pixel over. Its column is drawn on whole pixels anyway, so the arrows' rows are tg's
    ///         solid 1, 3, 5, 7, 9 pixels, centred on a pixel, and not grey-edged even widths.
    /// </summary>
    [Test]
    public void TheColumnIsDrawnOnWholePixels()
    {
        foreach (var metrics in new[] { KsTguiScrollBarMetrics.Normal, KsTguiScrollBarMetrics.Thin })
        {
            var bar = new UIBox2(644.5f, 53.5f, 644.5f + metrics.BarWidth, 900.25f);
            var column = metrics.Column(bar, horizontal: false, scale: 1f);

            Assert.Multiple(() =>
            {
                Assert.That(column.Left, Is.EqualTo(MathF.Round(column.Left)), $"{metrics.BarWidth}px bar, left");
                Assert.That(column.Top, Is.EqualTo(MathF.Round(column.Top)), $"{metrics.BarWidth}px bar, top");
                Assert.That(column.Width, Is.EqualTo(metrics.BarWidth), $"{metrics.BarWidth}px bar, still the bar's width");
                Assert.That(column.Height, Is.EqualTo(bar.Height + 2f * metrics.EndInset).Within(1f), $"{metrics.BarWidth}px bar, height");
            });
        }
    }

    [Test]
    public void MaskAlphaFollowsTguisGradientOnEachSide()
    {
        const float width = 300f;
        const float fade = KsTguiTabs.MaskWidth;
        var start = fade * KsTguiTabs.MaskOpaqueFraction;

        Assert.Multiple(() =>
        {
            // Left only: transparent up to 0.66 of the fade, a straight ramp to opaque at the fade, opaque after.
            Assert.That(KsTguiTabsMask.Alpha(0f, width, fade, 0f), Is.EqualTo(0f));
            Assert.That(KsTguiTabsMask.Alpha(start, width, fade, 0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(KsTguiTabsMask.Alpha((start + fade) / 2f, width, fade, 0f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(KsTguiTabsMask.Alpha(fade, width, fade, 0f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(KsTguiTabsMask.Alpha(fade + 50f, width, fade, 0f), Is.EqualTo(1f));
            Assert.That(KsTguiTabsMask.Alpha(width, width, fade, 0f), Is.EqualTo(1f), "Nothing fades at the right");

            // Right only: the mirror image.
            Assert.That(KsTguiTabsMask.Alpha(0f, width, 0f, fade), Is.EqualTo(1f), "Nothing fades at the left");
            Assert.That(KsTguiTabsMask.Alpha(width - fade, width, 0f, fade), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(KsTguiTabsMask.Alpha(width - (start + fade) / 2f, width, 0f, fade), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(KsTguiTabsMask.Alpha(width - start, width, 0f, fade), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(KsTguiTabsMask.Alpha(width, width, 0f, fade), Is.EqualTo(0f), "The last pixels are fully faded");

            // Both: the two multiply, and the middle is untouched.
            Assert.That(KsTguiTabsMask.Alpha(0f, width, fade, fade), Is.EqualTo(0f));
            Assert.That(KsTguiTabsMask.Alpha(width, width, fade, fade), Is.EqualTo(0f));
            Assert.That(KsTguiTabsMask.Alpha(width / 2f, width, fade, fade), Is.EqualTo(1f));

            // Neither: no mask at all, even at the very edge.
            Assert.That(KsTguiTabsMask.Alpha(0f, width, 0f, 0f), Is.EqualTo(1f));
            Assert.That(KsTguiTabsMask.Alpha(width, width, 0f, 0f), Is.EqualTo(1f));
        });
    }

    [Test]
    public void MaskParametersScaleWithTheUi()
    {
        var one = KsTguiTabsMask.Parameters(KsTguiTabs.MaskWidth, 0f, 300f, 1f);
        var two = KsTguiTabsMask.Parameters(KsTguiTabs.MaskWidth, 0f, 600f, 2f);

        Assert.Multiple(() =>
        {
            Assert.That(one, Is.EqualTo(new KsTguiTabsMaskParameters(300f, 39f, 0f)));
            Assert.That(two, Is.EqualTo(new KsTguiTabsMaskParameters(600f, 78f, 0f)));

            // Twice the pixels, the same picture.
            Assert.That(KsTguiTabsMask.Alpha(60f, two), Is.EqualTo(KsTguiTabsMask.Alpha(30f, one)).Within(1e-5f));
        });
    }
}
