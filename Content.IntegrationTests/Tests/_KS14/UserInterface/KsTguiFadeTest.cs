using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     What tgui controls and style boxes draw by hand has to take a parent's fade once. The engine applies the handle's
///         modulate to rectangles but not to raw vertices, so it is easy to leave out of one and to apply twice to the other.
/// </summary>
public sealed class KsTguiFadeTest : GameTest
{
    private static readonly UIBox2 Box = new(0f, 0f, 200f, 60f);

    [Test]
    public async Task HandDrawnControlsTakeTheFadeOnce()
    {
        await Client.WaitAssertion(() =>
        {
            var gauge = new KsTguiRoundGauge { MinValue = 0f, MaxValue = 100f, Value = 90f, AlertAfter = 70f };
            gauge.AddRange(KsTguiColor.Bad, 50f, 100f);

            var chart = new KsTguiChartLine { FillColor = Color.Red };
            chart.SetData([new Vector2(0f, 0f), new Vector2(1f, 5f), new Vector2(2f, 3f)]);

            var knob = new KsTguiKnob();
            knob.SetValue(40f);

            var slider = new KsTguiSlider();
            slider.SetValue(40f);

            Control[] controls =
            [
                gauge,
                chart,
                knob,
                slider,
                new KsTguiProgressBar { Value = 0.5f },
                new KsTguiImageButton { Text = "Name" },
                new KsTguiDivider(),
            ];

            var draw = typeof(Control).GetMethod("Draw", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(DrawingHandleScreen)]);

            using (Assert.EnterMultipleScope())
            {
                foreach (var control in controls)
                {
                    control.Measure(Box.Size);
                    control.Arrange(Box);
                    AssertFadesOnce(control.GetType().Name, handle => draw.Invoke(control, [handle]));
                }
            }
        });
    }

    [Test]
    public async Task HandDrawnStyleBoxesTakeTheFadeOnce()
    {
        await Client.WaitAssertion(() =>
        {
            StyleBox[] boxes =
            [
                new KsTguiHazardStyleBox(),
                new KsTguiNoticeStyleBox(Color.Blue),
                new KsTguiScrollThumbStyleBox(Color.Gray, horizontal: false),
                new KsTguiScrollTrackStyleBox(Color.Gray, horizontal: false, trackColor: Color.Blue),
                new KsTguiStyleBox(Color.Blue) { BorderColor = Color.Gray, BorderThickness = new Thickness(1f) },
                new KsTguiStyleBox(Color.Blue, radius: 4f) { BorderColor = Color.Gray, BorderThickness = new Thickness(1f) },
                new KsTguiTitleBarStyleBox(Color.Blue),
                new KsTguiWindowBackgroundStyleBox(Texture.White, Color.Blue, Color.Gray, Color.White),
            ];

            using (Assert.EnterMultipleScope())
            {
                foreach (var box in boxes)
                    AssertFadesOnce(box.GetType().Name, handle => box.Draw(handle, Box, uiScale: 1f));

                // Too small to have an inside, which is drawn another way.
                var hazard = new KsTguiHazardStyleBox();
                AssertFadesOnce("a tiny hazard box", handle => hazard.Draw(handle, new UIBox2(0f, 0f, 1f, 1f), uiScale: 1f));
            }
        });
    }

    private static void AssertFadesOnce(string name, Action<DrawingHandleScreen> draw)
    {
        const float fade = 0.25f;
        var plain = Draw(draw, Color.White);
        var faded = Draw(draw, Color.White.WithAlpha(fade));

        Assert.That(plain, Is.Not.Empty, $"{name} drew nothing");
        Assert.That(faded, Has.Count.EqualTo(plain.Count), name);

        for (var i = 0; i < plain.Count; i++)
        {
            if (MathF.Abs(faded[i].A - plain[i].A * fade) <= 0.001f)
                continue;

            Assert.Fail($"{name}: a colour of opacity {plain[i].A} was drawn at {faded[i].A} under a fade of {fade}");
            return;
        }
    }

    private static List<Color> Draw(Action<DrawingHandleScreen> draw, Color modulate)
    {
        var handle = new KsRecordingDrawingHandle(Matrix3x2.Identity) { Modulate = modulate };
        draw(handle);
        return handle.Colors;
    }
}
