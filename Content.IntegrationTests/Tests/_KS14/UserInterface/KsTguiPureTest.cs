using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Chat;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Stylesheets.Fonts;
using Content.Client.UserInterface.Controls;
using Content.Shared.Chat;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     The theme's arithmetic, which needs no client: what gets drawn can't be seen headlessly, but its shape can be checked.
/// </summary>
[TestOf(typeof(KsTguiGeometry))]
public sealed class KsTguiPureTest
{
    private const float CornerSoftness = 0.5f;

    private static readonly Vector2[] Unused = [];

    [Test]
    public void RoundedLoopStaysOnTheBoxSides()
    {
        var box = new UIBox2(10f, 20f, 110f, 40f);
        const int segments = 3;
        var loop = new Vector2[KsTguiGeometry.RoundedLoopLength(segments)];

        KsTguiGeometry.RoundedLoop(box, 2f, 2f, 2f, 2f, segments, fringe: CornerSoftness, loop);

        foreach (var point in loop)
        {
            Assert.That(point.X, Is.InRange(box.Left - 0.01f, box.Right + 0.01f));
            Assert.That(point.Y, Is.InRange(box.Top - 0.01f, box.Bottom + 0.01f));
        }

        // Where an arc meets a side it ends exactly on the side, or the straight edges go soft too. Clockwise from the top left.
        var arcEnds = new[]
        {
            new Vector2(box.Left, box.Top + 2f), new Vector2(box.Left + 2f, box.Top),
            new Vector2(box.Right - 2f, box.Top), new Vector2(box.Right, box.Top + 2f),
            new Vector2(box.Right, box.Bottom - 2f), new Vector2(box.Right - 2f, box.Bottom),
            new Vector2(box.Left + 2f, box.Bottom), new Vector2(box.Left, box.Bottom - 2f),
        };

        for (var i = 0; i < arcEnds.Length; i++)
        {
            var end = loop[i / 2 * (segments + 1) + i % 2 * segments];
            Assert.That(Vector2.Distance(end, arcEnds[i]), Is.LessThan(0.001f), $"The end of the arc at {arcEnds[i]} is off its side.");
        }
    }

    /// <summary>
    ///     A true radius everywhere but the middle of the arc, which the fringe pushes out, so only the corners go soft.
    /// </summary>
    [Test]
    public void FringeBulgesOnlyTheMiddleOfAnArc()
    {
        const int segments = 4;
        const float radius = 8f;
        const float fringe = 0.2f; // Small enough that nothing reaches the sides and gets clamped.
        var loop = new Vector2[KsTguiGeometry.RoundedLoopLength(segments)];

        KsTguiGeometry.RoundedLoop(new UIBox2(0f, 0f, 100f, 100f), radius, radius, radius, radius, segments, fringe, loop);

        var centre = new Vector2(radius, radius);
        for (var i = 0; i <= segments; i++)
        {
            var expected = radius + fringe * MathF.Sin(MathF.PI * i / segments);
            Assert.That(Vector2.Distance(loop[i], centre), Is.EqualTo(expected).Within(0.001f));
        }
    }

    /// <summary>
    ///     A fringe bigger than the corner would carry the arc past the box's sides, which a border's corner doesn't.
    /// </summary>
    [Test]
    public void FringeLargerThanTheCornerStaysInTheBox()
    {
        var box = new UIBox2(0f, 0f, 20f, 20f);
        var loop = new Vector2[KsTguiGeometry.RoundedLoopLength(segments: 4)];

        KsTguiGeometry.RoundedLoop(box, 1f, 1f, 1f, 1f, segments: 4, fringe: 2f, loop);

        foreach (var point in loop)
        {
            Assert.That(point.X, Is.InRange(0f, 20f));
            Assert.That(point.Y, Is.InRange(0f, 20f));
        }
    }

    [Test]
    public void RoundedLoopClampsRadiiToTheBox()
    {
        var box = new UIBox2(0f, 0f, 4f, 4f);
        var loop = new Vector2[KsTguiGeometry.RoundedLoopLength(segments: 6)];

        KsTguiGeometry.RoundedLoop(box, 100f, 100f, 100f, 100f, segments: 6, fringe: 0f, loop);

        // Half the shorter side at most, so this box is a circle. Being inside the box alone proves nothing: the loop is clamped to it.
        var centre = new Vector2(2f, 2f);
        foreach (var point in loop)
        {
            Assert.That(float.IsFinite(point.X) && float.IsFinite(point.Y));
            Assert.That(Vector2.Distance(point, centre), Is.EqualTo(2f).Within(0.001f));
        }
    }

    [Test]
    public void SquareCornersCollapseToAPoint()
    {
        var box = new UIBox2(0f, 0f, 10f, 10f);
        var loop = new Vector2[KsTguiGeometry.RoundedLoopLength(segments: 3)];

        KsTguiGeometry.RoundedLoop(box, 0f, 0f, 0f, 0f, segments: 3, fringe: CornerSoftness, loop);

        Assert.That(loop[0], Is.EqualTo(Vector2.Zero));
        Assert.That(loop[1], Is.EqualTo(Vector2.Zero), "A fringe mustn't push a square corner out of the box");
    }

    /// <summary>
    ///     A window's first frame is smaller than its title bar. Nothing headless draws, so only this catches the assert.
    /// </summary>
    [TestCase(0f, 0f, 0f, 32f)]
    [TestCase(100f, 10f, 0f, 32f)]
    [TestCase(1f, 1f, 2f, 2f)]
    public void DeflatingPastTheBoxStaysValid(float width, float height, float side, float top)
    {
        var box = new UIBox2(5f, 5f, 5f + width, 5f + height);

        var deflated = KsTguiGeometry.Deflate(box, side, top, side, side);

        Assert.That(deflated.Width, Is.GreaterThanOrEqualTo(0f));
        Assert.That(deflated.Height, Is.GreaterThanOrEqualTo(0f));
    }

    /// <summary>
    ///     A browser blends in sRGB and the engine in linear light, so a CSS alpha has to be converted. These results are
    ///         tgui's own: a Divider over the window, a NoticeBox's dark stripe, and a Section.
    /// </summary>
    [TestCase(1f, 0.1f, "#262626", "#3C3C3C")]
    [TestCase(0f, 0.1f, "#9D7D49", "#8D7142")]
    [TestCase(0f, 0.33f, "#262626", "#191919")]
    public void TranslucentColoursLandWhereCssDoes(float overlay, float opacity, string backdropHex, string expectedHex)
    {
        var backdrop = Color.FromHex(backdropHex);
        var expected = Color.FromHex(expectedHex);

        var color = KsTguiPalettes.Translucent(new Color(overlay, overlay, overlay), opacity, backdrop);

        // What the engine's blend does with that: mix in linear light, then back to sRGB.
        var blended = Color.ToSrgb(Color.InterpolateBetween(Color.FromSrgb(backdrop), Color.FromSrgb(color), color.A));

        Assert.That(blended.R, Is.EqualTo(expected.R).Within(2f / 255f));
    }

    [Test]
    public void LogoKeepsItsAspectAndCentre()
    {
        var area = new UIBox2(0f, 32f, 400f, 600f);

        var logo = KsTguiGeometry.FitLogo(area);

        Assert.Multiple(() =>
        {
            Assert.That(logo.Width / logo.Height, Is.EqualTo(425f / 200f).Within(0.001f));

            // tgui's default 400x600 window draws it about 280 wide, at 70% of the width.
            Assert.That(logo.Width, Is.EqualTo(280f).Within(0.01f));
            Assert.That(logo.Center.X, Is.EqualTo(area.Center.X).Within(0.01f));
            Assert.That(logo.Center.Y, Is.EqualTo(area.Center.Y).Within(0.01f));
        });
    }

    [Test]
    public void LogoFitsAWideShortArea()
    {
        var area = new UIBox2(0f, 0f, 1000f, 100f);

        var logo = KsTguiGeometry.FitLogo(area);

        Assert.That(logo.Height, Is.EqualTo(70f).Within(0.01f), "The tighter axis should decide the size");
    }

    [Test]
    public void StripeOutsideTheBoxIsEmpty()
    {
        var polygon = new Vector2[6];
        var scratch = new Vector2[6];

        var count = KsTguiGeometry.ClipStripe(new Vector2(10f, 10f), 100f, 120f, polygon, scratch);

        Assert.That(count, Is.LessThan(3));
    }

    [Test]
    public void StripeIsClippedToTheBox()
    {
        var size = new Vector2(100f, 20f);
        var polygon = new Vector2[6];
        var scratch = new Vector2[6];

        var count = KsTguiGeometry.ClipStripe(size, 30f, 44f, polygon, scratch);

        Assert.That(count, Is.GreaterThanOrEqualTo(3));
        for (var i = 0; i < count; i++)
        {
            Assert.That(polygon[i].X, Is.InRange(-0.01f, size.X + 0.01f));
            Assert.That(polygon[i].Y, Is.InRange(-0.01f, size.Y + 0.01f));
            Assert.That(polygon[i].X + polygon[i].Y, Is.InRange(29.99f, 44.01f));
        }
    }

    /// <summary>
    ///     tgui's handles: south 6, east 3, a 20 corner. Ours to the north (4, so the title bar still moves the window) and
    ///         west (3), whose corners are only the ends of the edges.
    /// </summary>
    [TestCase(200f, 10f, true, KsTguiDragZone.Move)]
    [TestCase(200f, 31f, true, KsTguiDragZone.Move)]
    [TestCase(200f, 33f, true, KsTguiDragZone.None)]
    [TestCase(200f, 3f, true, KsTguiDragZone.Top)]
    [TestCase(200f, 5f, true, KsTguiDragZone.Move)]
    [TestCase(1f, 200f, true, KsTguiDragZone.Left)]
    [TestCase(5f, 200f, true, KsTguiDragZone.None)]
    [TestCase(1f, 1f, true, KsTguiDragZone.TopLeft)]
    [TestCase(15f, 2f, true, KsTguiDragZone.TopLeft)]
    [TestCase(10f, 10f, true, KsTguiDragZone.Move)]
    [TestCase(399f, 10f, true, KsTguiDragZone.TopRight)]
    [TestCase(385f, 2f, true, KsTguiDragZone.TopRight)]
    [TestCase(1f, 390f, true, KsTguiDragZone.BottomLeft)]
    [TestCase(15f, 398f, true, KsTguiDragZone.BottomLeft)]
    [TestCase(15f, 385f, true, KsTguiDragZone.None)]
    [TestCase(200f, 395f, true, KsTguiDragZone.Bottom)]
    [TestCase(398f, 200f, true, KsTguiDragZone.Right)]
    [TestCase(395f, 200f, true, KsTguiDragZone.None)]
    [TestCase(385f, 385f, true, KsTguiDragZone.BottomRight)]
    [TestCase(385f, 385f, false, KsTguiDragZone.None)]
    [TestCase(200f, 395f, false, KsTguiDragZone.None)]
    [TestCase(200f, 10f, false, KsTguiDragZone.Move)]
    [TestCase(200f, 2f, false, KsTguiDragZone.Move)]
    [TestCase(1f, 200f, false, KsTguiDragZone.None)]
    public void WindowZones(float x, float y, bool resizable, KsTguiDragZone expected)
    {
        var zone = KsTguiWindowZones.Classify(new Vector2(x, y), new Vector2(400f, 400f), resizable);

        Assert.That(zone, Is.EqualTo(expected));
    }

    [TestCase("air alarm", "Air Alarm")]
    [TestCase("head of security", "Head of Security")]
    [TestCase("pwr game vendor", "Pwr Game Vendor")]
    [TestCase("a tale of the sea", "A Tale of the Sea")]
    [TestCase("id card console", "id Card Console")] // tgui's own quirk.
    [TestCase("Central Primary Hallway Air Alarm", "Central Primary Hallway Air Alarm")]
    [TestCase("NanoMed", "NanoMed")]
    [TestCase("пожарная тревога", "пожарная тревога")]
    [TestCase("", "")]
    public void TitlesFollowTgui(string title, string expected)
    {
        Assert.That(KsTguiText.FormatTitle(title), Is.EqualTo(expected));
    }

    [TestCase(FontKind.Regular, "Verdana")]
    [TestCase(FontKind.Bold, "Verdana-Bold")]
    [TestCase(FontKind.Italic, "Verdana-Italic")]
    [TestCase(FontKind.BoldItalic, "Verdana-BoldItalic")]
    public void FaceSelectionMatchesThePostscriptName(FontKind kind, string expected)
    {
        var faces = new List<string> { "Arial", "Verdana-Bold", "Verdana-BoldItalic", "Verdana", "Verdana-Italic", "VerdanaPro" };

        Assert.That(KsTguiFonts.SelectFace(faces, name => name, kind), Is.EqualTo(expected));
    }

    [Test]
    public void NoVerdanaMeansNoFace()
    {
        var faces = new List<string> { "Arial", "DejaVuSans" };

        Assert.That(KsTguiFonts.SelectFace(faces, name => name, FontKind.Regular), Is.Null);
    }

    /// <summary>
    ///     Every window on the list is a window the chrome handles, and the private ones resolve, so a rename does not
    ///         quietly drop a window from the theme.
    /// </summary>
    [Test]
    public void TheAdminWindowListNamesRealWindows()
    {
        var clientAssembly = typeof(KsTguiAdminWindows).Assembly;

        Assert.Multiple(() =>
        {
            foreach (var type in KsTguiAdminWindows.WindowTypes)
                Assert.That(type.IsAssignableTo(typeof(DefaultWindow)) || type.IsAssignableTo(typeof(FancyWindow)), type.Name + " is a window with tgui chrome");

            foreach (var name in KsTguiAdminWindows.NestedWindowTypeNames)
            {
                var type = clientAssembly.GetType(name);
                Assert.That(type, Is.Not.Null, name + " exists");
                Assert.That(type!.IsAssignableTo(typeof(DefaultWindow)), name + " is a DefaultWindow");
            }
        });
    }

    /// <summary>
    ///     <c>repeating-linear-gradient(45deg, #ffc107 0 15px, #000 15px 30px)</c> in tiles from the top left: a 45deg
    ///         gradient starts at each tile's bottom left corner, so a stripe edge runs through the top left corner, with yellow
    ///         to its right and black below it.
    /// </summary>
    [Test]
    public void TheHazardPatternIsTheCssGradient()
    {
        var diagonal = MathF.Sqrt(2f);

        Assert.Multiple(() =>
        {
            Assert.That(KsTguiHazardStyleBox.IsBlack(new Vector2(1f, 0f)), Is.False, "Right of the corner: the start of a yellow band");
            Assert.That(KsTguiHazardStyleBox.IsBlack(new Vector2(0f, 1f)), Is.True, "Below it: the end of a black band");
            Assert.That(KsTguiHazardStyleBox.IsBlack(new Vector2(15f * diagonal + 1f, 0f)), Is.True, "15px across the stripes, black");
            Assert.That(KsTguiHazardStyleBox.IsBlack(new Vector2(30f * diagonal + 1f, 0f)), Is.False, "and 30px, yellow again");
            Assert.That(KsTguiHazardStyleBox.IsBlack(new Vector2(40f, 40f)), Is.False, "Stripes run from top left to bottom right");
            Assert.That(KsTguiHazardStyleBox.IsBlack(new Vector2(0f, 2f), uiScale: 2f), Is.True, "and scale with the UI");
            Assert.That(KsTguiHazardStyleBox.IsBlack(new Vector2(2f * (15f * diagonal + 1f), 0f), uiScale: 2f), Is.True);
        });
    }

    /// <summary>
    ///     Every point of a box is inside a drawn stripe exactly when the pattern says it is black.
    /// </summary>
    [Test]
    public void TheDrawnHazardStripesAreThePattern()
    {
        var box = new KsTguiHazardStyleBox();

        foreach (var (size, scale) in new[] { (new Vector2(137f, 53f), 1f), (new Vector2(53f, 137f), 1f), (new Vector2(211f, 40f), 1.5f) })
        {
            var inner = UIBox2.FromDimensions(new Vector2(17f, 9f), size);
            var count = box.StripeTriangles(inner, scale, Color.Black, out var vertices);
            var triangles = vertices.Take(count).ToArray();
            Assert.That(triangles.Length % 3, Is.EqualTo(0));

            var mismatches = new List<string>();
            for (var y = 0.5f; y < size.Y; y += 1f)
            {
                for (var x = 0.5f; x < size.X; x += 1f)
                {
                    var local = new Vector2(x, y);

                    // Too close to an edge to call.
                    var along = (x - y) / MathF.Sqrt(2f) / scale;
                    var toEdge = MathF.Abs(along / 15f - MathF.Round(along / 15f)) * 15f;
                    if (toEdge < 0.25f)
                        continue;

                    var drawn = InsideAny(triangles, inner.TopLeft + local);
                    if (drawn != KsTguiHazardStyleBox.IsBlack(local, scale))
                        mismatches.Add($"{local} drawn={drawn}");
                }
            }

            Assert.That(mismatches, Is.Empty, $"size {size} at {scale}: {string.Join(", ", mismatches.Take(10))}");
        }
    }

    private static bool InsideAny(DrawVertexUV2DColor[] triangles, Vector2 point)
    {
        for (var i = 0; i < triangles.Length; i += 3)
        {
            if (Inside(triangles[i].Position, triangles[i + 1].Position, triangles[i + 2].Position, point))
                return true;
        }

        return false;
    }

    private static bool Inside(Vector2 a, Vector2 b, Vector2 c, Vector2 point)
    {
        static float Cross(Vector2 from, Vector2 to, Vector2 p) => (to.X - from.X) * (p.Y - from.Y) - (to.Y - from.Y) * (p.X - from.X);

        var d1 = Cross(a, b, point);
        var d2 = Cross(b, c, point);
        var d3 = Cross(c, a, point);
        var negative = d1 < 0f || d2 < 0f || d3 < 0f;
        var positive = d1 > 0f || d2 > 0f || d3 > 0f;
        return !(negative && positive);
    }

    [Test]
    public void CubicBezierMatchesCss()
    {
        Assert.That(KsTguiRoundGauge.CubicBezier(0f, 0f, 1f, 1f, 0.3f), Is.EqualTo(0.3f).Within(0.001f), "the identity curve");
        Assert.That(KsTguiRoundGauge.NeedleEase(0.5f), Is.EqualTo(0.5f).Within(0.001f), "ease-in-out is symmetric");
        Assert.That(KsTguiRoundGauge.NeedleEase(0.25f), Is.EqualTo(0.1292f).Within(0.002f), "ease-in-out starts slowly");
        Assert.That(KsTguiRoundGauge.CubicBezier(0.25f, 0.1f, 0.25f, 1f, 0.5f), Is.EqualTo(0.8024f).Within(0.002f), "ease at its middle");
        Assert.That(KsTguiRoundGauge.CubicBezier(0.34f, 1.56f, 0.64f, 1f, 0.5f), Is.GreaterThan(1f), "the alert's curve overshoots");
        Assert.That(KsTguiRoundGauge.NeedleEase(0f), Is.EqualTo(0f));
        Assert.That(KsTguiRoundGauge.NeedleEase(1f), Is.EqualTo(1f));
    }

    /// <summary>
    ///     The "!" is a hole in the triangle, so a point in it is covered by none of the glyph's pieces, a point beside it is,
    ///         and a point outside the triangle is not.
    /// </summary>
    [Test]
    public void RoundGaugeAlertGlyphHasAHole()
    {
        Assert.That(KsTguiRoundGauge.AlertGlyphCovers(new Vector2(50f, 25f)), Is.False, "the stem of the \"!\"");
        Assert.That(KsTguiRoundGauge.AlertGlyphCovers(new Vector2(50f, 37f)), Is.False, "its dot");
        Assert.That(KsTguiRoundGauge.AlertGlyphCovers(new Vector2(50f, 33.5f)), Is.True, "the gap between them");
        Assert.That(KsTguiRoundGauge.AlertGlyphCovers(new Vector2(42f, 38f)), Is.True, "the triangle beside it");
        Assert.That(KsTguiRoundGauge.AlertGlyphCovers(new Vector2(50f, 8f)), Is.False, "above the apex");
        Assert.That(KsTguiRoundGauge.AlertGlyphCovers(new Vector2(30f, 38f)), Is.False, "outside the triangle");
    }

    [Test]
    public void ChatPagesSurviveTheirCvar()
    {
        var raw = KsTguiChatPages.Serialize(
        [
            new KsTguiChatPage { Id = "main", Name = "Main", Channels = (ChatChannel)ushort.MaxValue },
            new KsTguiChatPage { Id = "page3", Name = "Radio, loud", Channels = ChatChannel.Radio, HideUnread = true },
        ]);

        var loaded = KsTguiChatPages.Deserialize(raw);
        Assert.That(loaded, Has.Count.EqualTo(2));
        Assert.That(loaded[1].Name, Is.EqualTo("Radio  loud"), "the separators are cleaned from a name");
        Assert.That(loaded[1].Channels, Is.EqualTo(ChatChannel.Radio));
        Assert.That(loaded[1].HideUnread, Is.True);
        Assert.That(KsTguiChatPages.Deserialize("garbage;;a,b"), Is.Empty);
    }
}
