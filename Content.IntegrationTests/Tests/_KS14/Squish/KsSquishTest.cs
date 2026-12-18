#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Squish;
using Content.Shared.Sprite;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Squish;

/// <summary>
///     The generalized squish system: applies the TG vertical/horizontal scale, keeps it for the duration, and
///         restores the original scale when it ends or the component shuts down.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSquishSystem))]
public sealed class KsSquishTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _target = "KsSquishTestTarget";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsSquishTestTarget
";

    [TestCase(false)]
    [TestCase(true)]
    public async Task SquishAppliesScaleThenRestoresAfterDuration(bool horizontal)
    {
        var map = await Pair.CreateTestMap();
        var duration = TimeSpan.FromSeconds(0.5);
        EntityUid target = default;
        Vector2 original = default;
        Vector2 expected = default;

        await Server.WaitAssertion(() =>
        {
            target = SEntMan.SpawnEntity(_target, map.GridCoords);
            var visuals = SEntMan.System<SharedScaleVisualsSystem>();
            var squish = SEntMan.System<KsSquishSystem>();
            original = visuals.GetSpriteScale(target);

            Assert.That(squish.TrySquish(target, duration, horizontal), Is.True, "TrySquish accepts a positive duration");
            Assert.That(SEntMan.HasComponent<KsSquishedComponent>(target), Is.True, "the squished component is applied");
            var squished = SEntMan.GetComponent<KsSquishedComponent>(target);
            Assert.That(squished.Horizontal, Is.EqualTo(horizontal), "the orientation is stored");
            Assert.That((squished.EndTime - SGameTiming.CurTime).TotalSeconds,
                Is.EqualTo(duration.TotalSeconds).Within(SGameTiming.TickPeriod.TotalSeconds * 2),
                "the squish ends after the requested duration");

            var factor = horizontal ? new Vector2(5f / 7f, 7f / 5f) : new Vector2(7f / 5f, 5f / 7f);
            expected = original * factor;
            var scale = visuals.GetSpriteScale(target);
            Assert.That(scale.X, Is.EqualTo(expected.X).Within(0.001f), "x scale is the expected squish factor");
            Assert.That(scale.Y, Is.EqualTo(expected.Y).Within(0.001f), "y scale is the expected squish factor");
        });

        await Pair.RunSeconds((float)duration.TotalSeconds + 0.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsSquishedComponent>(target), Is.False,
                "the squished component is removed after its duration");
            var scale = SEntMan.System<SharedScaleVisualsSystem>().GetSpriteScale(target);
            Assert.That(scale.X, Is.EqualTo(original.X).Within(0.001f), "the original x scale is restored");
            Assert.That(scale.Y, Is.EqualTo(original.Y).Within(0.001f), "the original y scale is restored");
        });
    }

    [Test]
    public async Task RepeatedHorizontalSquishesAccumulateToMaximumThenRestore()
    {
        var map = await Pair.CreateTestMap();
        var duration = TimeSpan.FromSeconds(30);
        const int maxLevel = 3;
        EntityUid target = default;
        Vector2 original = default;

        await Server.WaitAssertion(() =>
        {
            target = SEntMan.SpawnEntity(_target, map.GridCoords);
            var visuals = SEntMan.System<SharedScaleVisualsSystem>();
            var squish = SEntMan.System<KsSquishSystem>();
            original = visuals.GetSpriteScale(target);

            for (var call = 1; call <= maxLevel + 1; call++)
            {
                Assert.That(squish.TrySquish(target, duration, horizontal: true, maxLevel: maxLevel), Is.True,
                    $"squish {call} is applied");
                var component = SEntMan.GetComponent<KsSquishedComponent>(target);
                var expectedLevel = Math.Min(call, maxLevel);
                Assert.That(component.Level, Is.EqualTo(expectedLevel), $"squish {call} has the expected level");
                Assert.That(component.Horizontal, Is.True, "horizontal squish orientation is stored");
                Assert.That((component.EndTime - SGameTiming.CurTime).TotalSeconds,
                    Is.EqualTo(duration.TotalSeconds).Within(SGameTiming.TickPeriod.TotalSeconds * 2),
                    "each squish refreshes the duration");

                var widthFactor = MathF.Pow(5f / 7f, expectedLevel);
                var heightFactor = MathF.Pow(7f / 5f, expectedLevel);
                var scale = visuals.GetSpriteScale(target);
                Assert.That(scale.X, Is.EqualTo(original.X * widthFactor).Within(0.001f),
                    $"squish {call} width factor");
                Assert.That(scale.Y, Is.EqualTo(original.Y * heightFactor).Within(0.001f),
                    $"squish {call} height factor");
            }

            SEntMan.RemoveComponent<KsSquishedComponent>(target);
            var restored = visuals.GetSpriteScale(target);
            Assert.That(restored.X, Is.EqualTo(original.X).Within(0.001f), "original width is restored");
            Assert.That(restored.Y, Is.EqualTo(original.Y).Within(0.001f), "original height is restored");
        });
    }

    [Test]
    public async Task RemovingSquishedComponentRestoresScaleEarly()
    {
        var map = await Pair.CreateTestMap();
        EntityUid target = default;
        Vector2 original = default;

        await Server.WaitAssertion(() =>
        {
            target = SEntMan.SpawnEntity(_target, map.GridCoords);
            var visuals = SEntMan.System<SharedScaleVisualsSystem>();
            original = visuals.GetSpriteScale(target);
            Assert.That(SEntMan.System<KsSquishSystem>().TrySquish(target, TimeSpan.FromSeconds(30)), Is.True);
            Assert.That(visuals.GetSpriteScale(target), Is.Not.EqualTo(original), "precondition: squished scale applied");
            SEntMan.RemoveComponent<KsSquishedComponent>(target);
            var scale = visuals.GetSpriteScale(target);
            Assert.That(scale.X, Is.EqualTo(original.X).Within(0.001f), "shutdown restores x scale immediately");
            Assert.That(scale.Y, Is.EqualTo(original.Y).Within(0.001f), "shutdown restores y scale immediately");
        });
    }
}
