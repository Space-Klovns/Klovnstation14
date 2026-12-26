using System.Numerics;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.Shared._KS14.Extraction.ExfilHud;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Which rows of the exfil panel flash: those whose status changed, once, and no others. Rules only, no controls.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExfilRowFlashes))]
public sealed class KsRaidExfilRowFlashesTest
{
    private static readonly EntityUid RaidMap = new(7);
    private static readonly EntityUid OtherRaidMap = new(8);
    private static readonly TimeSpan Start = TimeSpan.FromSeconds(100);
    private static readonly Vector2 First = new(3f, 4f);
    private static readonly Vector2 Second = new(30f, 4f);

    private static KsRaidExfilRow Row(KsRaidExfilStatus status, Vector2? position)
    {
        return new KsRaidExfilRow("01", "exit", "status", status, position);
    }

    private static float Strongest(KsRaidExfilRowFlashes flashes, TimeSpan from, Vector2 position)
    {
        var strongest = 0f;
        for (var share = 0f; share < 1f; share += 0.01f)
            strongest = MathF.Max(strongest, flashes.GetStrength(from + KsRaidExfilRowFlashes.FlashTime * share, position));

        return strongest;
    }

    [Test]
    public void OnlyAChangedRowFlashesAndItEnds()
    {
        var flashes = new KsRaidExfilRowFlashes();
        flashes.Update(Start, RaidMap, [Row(KsRaidExfilStatus.Ready, First), Row(KsRaidExfilStatus.Available, Second)]);
        Assert.That(Strongest(flashes, Start, First), Is.Zero, "nothing flashes for being shown first");

        flashes.Update(Start, RaidMap, [Row(KsRaidExfilStatus.Conditional, First), Row(KsRaidExfilStatus.Available, Second)]);
        Assert.Multiple(() =>
        {
            Assert.That(Strongest(flashes, Start, First), Is.GreaterThan(0.9f), "the changed one flashes");
            Assert.That(Strongest(flashes, Start, Second), Is.Zero, "the other doesn't");
            Assert.That(Strongest(flashes, Start + KsRaidExfilRowFlashes.FlashTime, First), Is.Zero, "and it is over after a while");
        });
    }

    [Test]
    public void AnExitJustFoundDoesNotFlash()
    {
        var flashes = new KsRaidExfilRowFlashes();
        flashes.Update(Start, RaidMap, [Row(KsRaidExfilStatus.Unknown, null)]);
        flashes.Update(Start, RaidMap, [Row(KsRaidExfilStatus.Available, First)]);

        Assert.That(Strongest(flashes, Start, First), Is.Zero);
    }

    [Test]
    public void AnotherRaidStartsAfresh()
    {
        var flashes = new KsRaidExfilRowFlashes();
        flashes.Update(Start, RaidMap, [Row(KsRaidExfilStatus.Closed, First)]);
        flashes.Update(Start, OtherRaidMap, [Row(KsRaidExfilStatus.Available, First)]);

        Assert.That(Strongest(flashes, Start, First), Is.Zero, "the last raid's exit there is not this one");
    }
}
