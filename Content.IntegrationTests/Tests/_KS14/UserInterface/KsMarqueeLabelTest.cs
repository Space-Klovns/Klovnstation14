#nullable enable
using Content.Client._KS14.UserInterface.Controls;
using Content.IntegrationTests.Fixtures;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     Text too wide for its room scrolls to its end and back, resting at both; text that fits stays put.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMarqueeLabel))]
public sealed class KsMarqueeLabelTest : GameTest
{
    [Test]
    public void RestsAtBothEndsAndReturns()
    {
        const float overflow = 80f;
        var rest = KsMarqueeLabel.RestTime;
        var move = TimeSpan.FromSeconds(overflow / KsMarqueeLabel.ScrollSpeed);
        float At(TimeSpan elapsed) => KsMarqueeLabel.GetOffset(elapsed, overflow);

        Assert.Multiple(() =>
        {
            Assert.That(At(TimeSpan.Zero), Is.Zero, "starts at its start");
            Assert.That(At(rest * 0.9), Is.Zero, "rests there");
            Assert.That(At(rest + move * 0.5), Is.EqualTo(overflow / 2f).Within(0.1f), "on its way");
            Assert.That(At(rest + move * 1.01), Is.EqualTo(overflow).Within(0.1f), "the end is readable");
            Assert.That(At(rest * 1.9 + move), Is.EqualTo(overflow).Within(0.1f), "rests there as long");
            Assert.That(At(rest * 2 + move * 1.25), Is.EqualTo(overflow * 0.75f).Within(0.1f), "and comes back");
            Assert.That(At(rest * 2.5 + move * 2), Is.Zero, "then rests at the start again");
            Assert.That(KsMarqueeLabel.GetOffset(rest + move, 0f), Is.Zero, "nothing hidden, nothing to scroll");
        });
    }

    [Test]
    public async Task OnlyTextThatDoesNotFitMoves()
    {
        KsMarqueeLabel wide = default!;
        KsMarqueeLabel narrow = default!;
        await Client.WaitPost(() =>
        {
            wide = Make(1000f);
            narrow = Make(60f);
        });
        await Pair.RunTicksSync(5);

        var narrowFurthest = 0f;
        var narrowLeft = 0f;
        var wideFurthest = 0f;
        for (var i = 0; i < 2000 && (narrow.Overflow <= 0f || narrowFurthest < narrow.Overflow - 0.5f); i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                narrowFurthest = MathF.Max(narrowFurthest, narrow.Offset);
                narrowLeft = MathF.Min(narrowLeft, narrow.Label.Position.X);
                wideFurthest = MathF.Max(wideFurthest, wide.Offset);
            });
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(narrow.Overflow, Is.GreaterThan(0f), "precondition: the text doesn't fit");
            Assert.That(narrowFurthest, Is.EqualTo(narrow.Overflow).Within(1f), "scrolls until its end shows");
            Assert.That(narrowLeft, Is.LessThan(-narrow.Overflow / 2f), "and the label itself moves");
            Assert.That(wideFurthest, Is.Zero, "text that fits stays put");
            wide.Orphan();
            narrow.Orphan();
        });
    }

    private KsMarqueeLabel Make(float width)
    {
        var marquee = new KsMarqueeLabel { SetWidth = width };
        marquee.Label.Text = "a rather long name for an extraction point";
        Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(marquee);
        return marquee;
    }
}
