#nullable enable
using System.Numerics;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.ExfilHud;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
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
}
