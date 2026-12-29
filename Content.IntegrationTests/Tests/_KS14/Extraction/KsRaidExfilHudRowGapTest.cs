#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Extraction.ExfilHud;
using Content.Shared._KS14.Extraction.Response;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The lines of the open exfil panel cover it without a gap the game would show through, whatever the UI scale.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExfilRowBox))]
public sealed class KsRaidExfilHudRowGapTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task NoGapBetweenTheLines()
    {
        LayoutContainer parent = default!;
        KsRaidExfilHudControl panel = default!;
        var rows = Enumerable.Range(1, 6)
            .Select(number => new KsRaidExfilRow($"{number:D2}", "exit", "status", KsRaidExfilStatus.Available, new Vector2(number, 0f)))
            .ToList();
        var view = new KsRaidExfilHudView(rows, 1, new EntityUid(7), Vector2.Zero, Angle.Zero, null, false, KsRaidResonatorControlStage.WindingUp);

        await Client.WaitPost(() =>
        {
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            panel = new KsRaidExfilHudControl();
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
        });

        await OverrideCVar(Side.Client, CVars.ResAutoScaleEnabled, false);
        foreach (var scale in new[] { 1f, 1.1f, 1.25f, 1.33f, 1.5f, 1.75f })
        {
            await OverrideCVar(Side.Client, CVars.DisplayUIScale, scale);
            for (var i = 0; i < 5; i++)
            {
                // Long enough to be all the way open.
                await Client.WaitPost(() => panel.Apply(view, 1f));
                await Pair.RunTicksSync(2);
            }

            await Client.WaitAssertion(() =>
            {
                Assert.That(panel.UIScale, Is.EqualTo(scale).Within(0.001f), "precondition: the scale is in use");

                var lines = Descendants(panel)
                    .OfType<PanelContainer>()
                    .Where(control => control.PanelOverride is KsRaidExfilRowBox && control.GlobalPixelPosition.X == panel.GlobalPixelPosition.X)
                    .Where(control => ((KsRaidExfilRowBox)control.PanelOverride!).BackgroundColor.A > 0f)
                    .Select(control => (Laid: (UIBox2)control.GlobalPixelRect, PaintedTo: GetPaintedTo(control)))
                    .OrderBy(line => line.Laid.Top)
                    .ToList();
                Assert.That(lines, Has.Count.EqualTo(rows.Count + 3), "precondition: the bar, the alert with what is behind it, and every row");

                // The alert is over what is behind it, so what counts is how far down any line so far reaches.
                for (var i = 1; i < lines.Count; i++)
                {
                    Assert.That(lines.Take(i).Max(line => line.PaintedTo), Is.GreaterThanOrEqualTo(lines[i].Laid.Top),
                        $"at scale {scale}, line {i} is painted down to the next: {string.Join(", ", lines)}");
                }
            });
        }

        await Client.WaitPost(() => parent.Orphan());
    }

    /// <summary>
    ///     How far down a line's box shows, after what any control it is in clips.
    /// </summary>
    private static float GetPaintedTo(Control line)
    {
        var bottom = KsRaidExfilRowBox.GetPainted(line.GlobalPixelRect).Bottom;
        for (var parent = line.Parent; parent != null; parent = parent.Parent)
        {
            if (parent.RectClipContent)
                bottom = MathF.Min(bottom, parent.GlobalPixelRect.Bottom);
        }

        return bottom;
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        return control.Children.SelectMany(child => Descendants(child).Prepend(child));
    }
}
