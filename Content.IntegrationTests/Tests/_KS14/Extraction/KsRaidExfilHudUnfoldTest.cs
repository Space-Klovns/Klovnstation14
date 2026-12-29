#nullable enable
using System;
using System.Collections.Generic;
using Content.Client._KS14.Tgui.Controls;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.Client._KS14.UserInterface.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction.ExfilHud;
using Content.Shared._KS14.Extraction.Response;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     How the exfil panel opens: from the time alone, to the left first, and only then down.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExfilHudControl))]
public sealed class KsRaidExfilHudUnfoldTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task UnfoldsLeftThenDown()
    {
        LayoutContainer parent = default!;
        KsRaidExfilHudControl panel = default!;
        KsRaidExfilRow[] rows =
        [
            new("01", "exit", "status", KsRaidExfilStatus.Ready, new Vector2(20f, 0f)),
            new("02", "unexplored", "?", KsRaidExfilStatus.Unknown, null),
        ];
        var view = new KsRaidExfilHudView(rows, 1, new EntityUid(7), Vector2.Zero, Angle.Zero, TimeSpan.FromSeconds(700), false);

        await Client.WaitPost(() =>
        {
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            panel = new KsRaidExfilHudControl();
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
        });

        async Task Step(float frameTime)
        {
            await Client.WaitPost(() => panel.Apply(view, frameTime));
            await Pair.RunTicksSync(2);
        }

        await Step(0f);
        var foldedSize = Vector2.Zero;
        await Client.WaitAssertion(() =>
        {
            foldedSize = panel.Size;
            Assert.That(panel.IsOpen, Is.True, "precondition: it opens on entering a raid");
            Assert.That(foldedSize.X, Is.GreaterThan(0f), "folded, the time shows");
            Assert.That(GetRoundedCorners(panel), Is.EqualTo(new[] { "TL TR BR BL" }), "a box by itself, round at every corner");
        });

        var sawBarAlone = false;
        var lastWidth = foldedSize.X;
        for (var i = 0; i < 100 && panel.RowsShare < 1f; i++)
        {
            await Step(0.02f);
            await Client.WaitAssertion(() =>
            {
                Assert.That(panel.Size.X, Is.GreaterThanOrEqualTo(lastWidth), "it only grows as it opens");
                if (panel.BarShare < 1f)
                    Assert.That(panel.Size.Y, Is.EqualTo(foldedSize.Y).Within(1f), "nothing comes down before the bar is out");
                else if (panel.RowsShare > 0f)
                    Assert.That(panel.Size.X, Is.EqualTo(lastWidth).Within(1f), "and the bar is all of the width");

                sawBarAlone |= panel.BarShare > 0f && panel.RowsShare == 0f && panel.Size.X > foldedSize.X;
                lastWidth = panel.Size.X;
            });
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(sawBarAlone, Is.True, "the bar comes out by itself");
            Assert.That(panel.RowsShare, Is.EqualTo(1f), "then the exits");
            Assert.That(panel.Size.Y, Is.GreaterThan(foldedSize.Y * 2f), "below it");

            // The bar, the time, and the rows: only the corners of the whole.
            Assert.That(GetRoundedCorners(panel), Is.EqualTo(new[] { "TL", "TR", "", "BR BL" }), "round only at the outline's corners");
        });

        // A click folds it, back to only the time.
        await Client.WaitPost(() =>
        {
            panel.Toggle();
            panel.Apply(view, 1f);
        });
        await Pair.RunTicksSync(2);
        await Client.WaitAssertion(() => Assert.That(panel.Size, Is.EqualTo(foldedSize), "folded again, only the time"));

        await Client.WaitPost(() => parent.Orphan());
    }

    /// <summary>
    ///     The damping override's alert folds out by itself while there is one, whether the panel is open or not, and says
    ///         which stage it is at; it takes no room otherwise.
    /// </summary>
    [Test]
    public async Task AlertShowsWhileThereIsAnOverride()
    {
        LayoutContainer parent = default!;
        KsRaidExfilHudControl panel = default!;
        KsRaidExfilRow[] rows = [new("01", "exit", "status", KsRaidExfilStatus.Ready, new Vector2(20f, 0f))];
        var idleView = new KsRaidExfilHudView(rows, 1, new EntityUid(7), Vector2.Zero, Angle.Zero, TimeSpan.FromSeconds(700), false);

        await Client.WaitPost(() =>
        {
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            panel = new KsRaidExfilHudControl();
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
        });

        bool PanelHasPoint(Vector2 point)
            => Client.ResolveDependency<IUserInterfaceManager>().MouseGetControl(
                new ScreenCoordinates((panel.GlobalPosition + point) * panel.UIScale, panel.Window!.Id)) == panel;

        async Task Settle(KsRaidResonatorControlStage stage)
        {
            // Long enough to fold all the way, out or in.
            for (var i = 0; i < 4; i++)
            {
                await Client.WaitPost(() => panel.Apply(idleView with { OverrideStage = stage }, 1f));
                await Pair.RunTicksSync(2);
            }
        }

        await Settle(KsRaidResonatorControlStage.Idle);
        var openSize = Vector2.Zero;
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.RowsShare, Is.EqualTo(1f), "precondition: open");
            Assert.That(panel.AlertText, Is.Null, "nothing to say");
            openSize = panel.Size;
        });

        await Settle(KsRaidResonatorControlStage.WindingUp);
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.AlertShare, Is.EqualTo(1f), "it folds out in the open panel");
            Assert.That(panel.Size.Y, Is.GreaterThan(openSize.Y), "on a line of its own");
        });

        await Client.WaitPost(() => panel.Toggle());
        await Settle(KsRaidResonatorControlStage.WindingUp);
        string? requestedText = null;
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.BarShare, Is.EqualTo(0f), "precondition: folded");
            Assert.That(panel.AlertShare, Is.EqualTo(1f), "it stays when the panel folds");
            Assert.That(PanelHasPoint(new Vector2(2f, 2f)), Is.False, "the empty corner beside the time isn't the panel's");
            Assert.That(PanelHasPoint(new Vector2(panel.Size.X - 2f, 2f)), Is.True, "the time is");
            Assert.That(PanelHasPoint(new Vector2(2f, panel.Size.Y - 2f)), Is.True, "and so is the alert");
            Assert.That(GetRoundedCorners(panel), Is.EqualTo(new[] { "TL TR", "TL BR BL" }), "round where the alert sticks out, square where the two meet");
            requestedText = panel.AlertText;
        });

        // The words change where they are, on the frame the stage does.
        await Client.WaitAssertion(() =>
        {
            panel.Apply(idleView with { OverrideStage = KsRaidResonatorControlStage.Running }, 0.05f);
            Assert.That(panel.AlertShare, Is.EqualTo(1f), "it stays out to change");
            Assert.That(panel.AlertText, Is.Not.Null.And.Not.EqualTo(requestedText), "with the new stage");
        });
        var activeText = panel.AlertText;

        await Settle(KsRaidResonatorControlStage.Idle);
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.AlertShare, Is.EqualTo(1f), "it stays a while to say the override was stopped");
            Assert.That(panel.AlertText, Is.Not.Null.And.Not.EqualTo(requestedText).And.Not.EqualTo(activeText));
        });

        // The pulse coming sends it away at once.
        idleView = idleView with { Purging = true };
        await Settle(KsRaidResonatorControlStage.Idle);
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.AlertText, Is.Null, "gone when the override is");
            Assert.That(panel.Size.Y, Is.LessThan(openSize.Y), "and its room with it");
        });

        await Client.WaitPost(() => parent.Orphan());
    }

    /// <summary>
    ///     The alert flashes, is blue rather than red once the override is stopped, and folds away with its words on it when
    ///         its player leaves the raid. The panel is then as wide as it was before it.
    /// </summary>
    [Test]
    public async Task AlertFlashesAndLeavesNothingBehind()
    {
        // In Russian the alert is the widest line of the panel, the more so without the time.
        await OverrideCVar(Side.Client, KsCCVars.ClientLocale, "ru-RU");
        await OverrideCVar(Side.Client, KsCCVars.ExtractionHudPulseTimer, false);

        LayoutContainer parent = default!;
        KsRaidExfilHudControl panel = default!;
        KsRaidExfilRow[] rows = [new("01", "exit", "status", KsRaidExfilStatus.Ready, new Vector2(20f, 0f))];
        var view = new KsRaidExfilHudView(rows, 1, new EntityUid(7), Vector2.Zero, Angle.Zero, TimeSpan.FromSeconds(700), false);

        await Client.WaitPost(() =>
        {
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            panel = new KsRaidExfilHudControl();
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
        });

        async Task Settle()
        {
            for (var i = 0; i < 4; i++)
            {
                await Client.WaitPost(() => panel.Apply(view, 1f));
                await Pair.RunTicksSync(2);
            }
        }

        Color GetAlertColor()
        {
            Control control = Descendants(panel).OfType<Label>().Single(label => label.Text == panel.AlertText);
            while (control is not PanelContainer { PanelOverride: KsRaidExfilRowBox })
            {
                control = control.Parent!;
            }

            return ((KsRaidExfilRowBox)((PanelContainer)control).PanelOverride!).BackgroundColor;
        }

        await Settle();
        var width = panel.Size.X;

        view = view with { OverrideStage = KsRaidResonatorControlStage.Running };
        await Settle();
        await Client.WaitAssertion(() =>
        {
            var color = GetAlertColor();
            Assert.That(color.R, Is.GreaterThan(color.B), "red while it is active");
        });

        view = view with { OverrideStage = KsRaidResonatorControlStage.Idle };
        await Settle();
        await Client.WaitAssertion(() =>
        {
            var color = GetAlertColor();
            Assert.That(color.B, Is.GreaterThan(color.R), "blue once it is stopped");
            Assert.That(panel.Size.X, Is.GreaterThan(width + 1f), "precondition: the alert widens the panel");
        });

        // The flash runs on real time.
        var (lowest, highest) = (1f, 0f);
        var end = DateTime.UtcNow + KsRaidExfilRowFlashes.FlashTime;
        while (DateTime.UtcNow < end && highest - lowest < 0.3f)
        {
            await Client.WaitPost(() =>
            {
                panel.Apply(view, 0.01f);
                lowest = MathF.Min(lowest, GetAlertColor().R);
                highest = MathF.Max(highest, GetAlertColor().R);
            });
            await Task.Delay(20);
        }

        Assert.That(highest - lowest, Is.GreaterThanOrEqualTo(0.3f), "it flashes white");

        view = view with { MapUid = new EntityUid(8) };
        await Client.WaitAssertion(() =>
        {
            var text = panel.AlertText;
            panel.Apply(view, 0.05f);
            Assert.That(panel.AlertShare, Is.InRange(0.01f, 0.99f), "it folds away");
            Assert.That(panel.AlertText, Is.Not.Null.And.EqualTo(text), "with its words on it");
        });

        await Settle();
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.AlertText, Is.Null, "precondition: gone");
            Assert.That(panel.Size.X, Is.EqualTo(width).Within(0.5f), "the panel is as wide as before");
        });

        await Client.WaitPost(() => parent.Orphan());
    }

    /// <summary>
    ///     A panel that shows what it showed last frame is not laid out again.
    /// </summary>
    [Test]
    public async Task IdlePanelIsNotLaidOutAgain([Values] bool isOpen)
    {
        LayoutContainer parent = default!;
        KsRaidExfilHudControl panel = default!;
        KsRaidExfilRow[] rows = [new("01", "exit", "status", KsRaidExfilStatus.Available, new Vector2(3f, 0f))];
        var view = new KsRaidExfilHudView(rows, 1, new EntityUid(7), Vector2.Zero, Angle.Zero, TimeSpan.FromSeconds(90.5), false, KsRaidResonatorControlStage.Running);

        await Client.WaitPost(() =>
        {
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            panel = new KsRaidExfilHudControl();
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
            panel.Apply(view, 0f);
            if (!isOpen)
                panel.Toggle();
        });

        for (var i = 0; i < 6; i++)
        {
            await Client.WaitPost(() => panel.Apply(view, 1f));
            await Pair.RunTicksSync(2);
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.RowsShare, Is.EqualTo(isOpen ? 1f : 0f), "precondition: open or folded");
            var laidOut = Descendants(panel).Prepend(panel).Where(control => control.VisibleInTree).ToList();
            Assert.That(laidOut.All(control => control.IsMeasureValid && control.IsArrangeValid), Is.True, "precondition: settled");

            // A little later in the same second.
            panel.Apply(view with { PulseRemaining = TimeSpan.FromSeconds(90.4) }, 0.01f);
            Assert.That(laidOut.Where(control => !control.IsMeasureValid || !control.IsArrangeValid), Is.Empty);

            panel.Apply(view with { PulseRemaining = TimeSpan.FromSeconds(89.9) }, 0.01f);
            Assert.That(laidOut.Where(control => !control.IsMeasureValid), Is.Not.Empty, "the next second is shown");
            parent.Orphan();
        });
    }

    /// <summary>
    ///     A player who changes the game's language has the whole panel in it, without it opening for that.
    /// </summary>
    [Test]
    public async Task FollowsTheLanguage()
    {
        LayoutContainer parent = default!;
        KsRaidExfilHudControl panel = default!;
        var view = new KsRaidExfilHudView([], 1, new EntityUid(7), Vector2.Zero, Angle.Zero, null, false, KsRaidResonatorControlStage.Running);

        // On the client's thread, as everything that shows text is told at once.
        var configurationManager = Client.ResolveDependency<IConfigurationManager>();
        var previousLocale = configurationManager.GetCVar(KsCCVars.ClientLocale);

        string[] GetTexts() => Descendants(panel).OfType<Label>().Where(label => label is not KsTguiIcon).Select(label => label.Text!).ToArray();

        await Client.WaitPost(() =>
        {
            configurationManager.SetCVar(KsCCVars.ClientLocale, "en-US");
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            panel = new KsRaidExfilHudControl();
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
            panel.Apply(view, 1f);
            panel.Toggle();
            panel.Apply(view, 1f);
        });

        await Client.WaitAssertion(() =>
        {
            try
            {
                var english = GetTexts();
                Assert.That(english, Has.Length.EqualTo(3), "precondition: the bar, the time and the alert");

                configurationManager.SetCVar(KsCCVars.ClientLocale, "ru-RU");
                panel.Apply(view, 1f);
                var russian = GetTexts();
                for (var i = 0; i < english.Length; i++)
                    Assert.That(russian[i], Is.Not.EqualTo(english[i]), "in the new language");

                Assert.That(panel.IsOpen, Is.False, "and still folded");
            }
            finally
            {
                parent.Orphan();
                configurationManager.SetCVar(KsCCVars.ClientLocale, previousLocale);
            }
        });
    }

    /// <summary>
    ///     The names line up, whatever the width of the digits before them, in every font the panel can be in.
    /// </summary>
    [Test]
    public async Task NamesStartInLine([Values("jura", "bender")] string font)
    {
        // On the client's thread, as the stylesheets are rebuilt at once; put back the same way below.
        var configurationManager = Client.ResolveDependency<IConfigurationManager>();
        var previousFont = configurationManager.GetCVar(KsCCVars.LobbyFont);
        await Client.WaitPost(() => configurationManager.SetCVar(KsCCVars.LobbyFont, font));

        LayoutContainer parent = default!;
        KsRaidExfilHudControl panel = default!;
        var rows = Enumerable.Range(1, 4)
            .Select(number => new KsRaidExfilRow($"{number:D2}", "unexplored", "?", KsRaidExfilStatus.Unknown, null))
            .ToList();
        var view = new KsRaidExfilHudView(rows, 1, new EntityUid(7), Vector2.Zero, Angle.Zero, null, false);

        await Client.WaitPost(() =>
        {
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            panel = new KsRaidExfilHudControl();
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
        });

        for (var i = 0; i < 3; i++)
        {
            await Client.WaitPost(() => panel.Apply(view, 1f));
            await Pair.RunTicksSync(2);
        }

        await Client.WaitAssertion(() =>
        {
            var starts = Descendants(panel).OfType<KsMarqueeLabel>().Select(name => name.GlobalPosition.X).ToList();
            parent.Orphan();
            configurationManager.SetCVar(KsCCVars.LobbyFont, previousFont);
            Assert.That(starts, Has.Count.EqualTo(rows.Count), "precondition: a name in every row");
            Assert.That(starts, Is.All.EqualTo(starts[0]).Within(0.01f));
        });
    }

    /// <summary>
    ///     The rounded corners of each line that shows, in the order they are drawn.
    /// </summary>
    private static string[] GetRoundedCorners(Control panel)
    {
        return Descendants(panel)
            .OfType<PanelContainer>()
            .Where(control => control.VisibleInTree)
            .Select(control => control.PanelOverride)
            .OfType<KsRaidExfilRowBox>()
            .Where(box => box.BackgroundColor.A > 0f)
            .Select(box => string.Join(" ", new[]
            {
                box.TopLeft ? "TL" : null,
                box.TopRight ? "TR" : null,
                box.BottomRight ? "BR" : null,
                box.BottomLeft ? "BL" : null,
            }.Where(corner => corner != null)))
            .ToArray();
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        return control.Children.SelectMany(child => Descendants(child).Prepend(child));
    }
}
