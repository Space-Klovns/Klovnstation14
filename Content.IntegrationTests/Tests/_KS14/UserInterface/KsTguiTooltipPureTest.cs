using System.Numerics;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Tooltips;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     Where a tooltip goes, how it eases in and how its shadow fades, which needs no client.
/// </summary>
[TestOf(typeof(KsTguiFeelUIController))]
public sealed class KsTguiTooltipPureTest
{
    private static readonly UIBox2 Bounds = new(0f, 0f, 400f, 300f);
    private static readonly Vector2 TooltipSize = new(100f, 20f);

    [Test]
    public void ATooltipOpensCentredBelowItsControl()
    {
        var (topLeft, placement) = KsTguiFeelUIController.Place(TooltipSize, new UIBox2(50f, 50f, 150f, 70f), Bounds, KsTguiTooltipPlacement.Bottom);

        Assert.That(placement, Is.EqualTo(KsTguiTooltipPlacement.Bottom));
        Assert.That(topLeft, Is.EqualTo(new Vector2(50f, 76f)), "Centred, 6px below.");
    }

    [Test]
    public void ATooltipWithNoRoomBelowFlipsAbove()
    {
        var (topLeft, placement) = KsTguiFeelUIController.Place(TooltipSize, new UIBox2(50f, 260f, 150f, 280f), Bounds, KsTguiTooltipPlacement.Bottom);

        Assert.That(placement, Is.EqualTo(KsTguiTooltipPlacement.Top));
        Assert.That(topLeft.Y, Is.EqualTo(260f - 6f - 20f));
    }

    [Test]
    public void ATooltipThatWouldFitNeitherWayTakesTheSideItOverflowsLeast()
    {
        var tall = new Vector2(100f, 290f);
        var (_, placement) = KsTguiFeelUIController.Place(tall, new UIBox2(50f, 20f, 150f, 40f), Bounds, KsTguiTooltipPlacement.Top);

        Assert.That(placement, Is.EqualTo(KsTguiTooltipPlacement.Bottom));
    }

    [Test]
    public void ATooltipSlidesAlongToStayInTheWindow()
    {
        var (leftEdge, _) = KsTguiFeelUIController.Place(TooltipSize, new UIBox2(0f, 50f, 20f, 70f), Bounds, KsTguiTooltipPlacement.Bottom);
        var (rightEdge, _) = KsTguiFeelUIController.Place(TooltipSize, new UIBox2(380f, 50f, 400f, 70f), Bounds, KsTguiTooltipPlacement.Bottom);

        Assert.That(leftEdge.X, Is.EqualTo(0f));
        Assert.That(rightEdge.X, Is.EqualTo(300f));
    }

    [Test]
    public void ARightTooltipFlipsLeftAtTheWindowsEdge()
    {
        var (fits, fitsPlacement) = KsTguiFeelUIController.Place(TooltipSize, new UIBox2(50f, 50f, 70f, 70f), Bounds, KsTguiTooltipPlacement.Right);
        var (flipped, flippedPlacement) = KsTguiFeelUIController.Place(TooltipSize, new UIBox2(300f, 50f, 320f, 70f), Bounds, KsTguiTooltipPlacement.Right);

        Assert.That(fitsPlacement, Is.EqualTo(KsTguiTooltipPlacement.Right));
        Assert.That(fits, Is.EqualTo(new Vector2(76f, 50f)), "6px right, centred on the control's height.");
        Assert.That(flippedPlacement, Is.EqualTo(KsTguiTooltipPlacement.Left));
        Assert.That(flipped.X, Is.EqualTo(300f - 6f - 100f));
    }

    [Test]
    public void TheEasingIsCssEase()
    {
        Assert.Multiple(() =>
        {
            Assert.That(KsTguiFeelUIController.CssEase(0f), Is.EqualTo(0f));
            Assert.That(KsTguiFeelUIController.CssEase(1f), Is.EqualTo(1f));

            // Values of cubic-bezier(0.25, 0.1, 0.25, 1), as browsers compute them.
            Assert.That(KsTguiFeelUIController.CssEase(0.25f), Is.EqualTo(0.4094f).Within(0.002f));
            Assert.That(KsTguiFeelUIController.CssEase(0.5f), Is.EqualTo(0.8024f).Within(0.002f));
        });
    }

    /// <summary>
    ///     The stacked rings add up to a blurred edge: a blurred box is at half its alpha on its edge, so a quarter of the 0.5
    ///         shadow next to the box, and less further out.
    /// </summary>
    [Test]
    public void TheShadowFadesOutwards()
    {
        var alphas = KsTguiTooltipHost.BuildLayerAlphas();

        var coverage = new float[alphas.Length];
        var outside = 1f;
        for (var i = alphas.Length - 1; i >= 0; i--)
        {
            outside *= 1f - alphas[i];
            coverage[i] = 1f - outside;
        }

        Assert.That(coverage[0], Is.InRange(0.2f, 0.25f), "Next to the box, a little under a quarter.");
        for (var i = 1; i < coverage.Length; i++)
            Assert.That(coverage[i], Is.LessThan(coverage[i - 1]), $"Band {i} should be lighter than the one inside it.");

        Assert.That(coverage[^1], Is.LessThan(0.01f), "The outermost band should be all but gone.");
    }
}
