#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Client._KS14.Graphics;
using Content.IntegrationTests.Fixtures;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Graphics;

/// <summary>
///     <see cref="KsRenderTargetCache{TKey}"/>: what an overlay keeps its render targets in never hands out one of the
///         wrong size, never asks for an empty one, and does not keep those of things no longer drawn.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRenderTargetCache<>))]
public sealed class KsRenderTargetCacheTest : GameTest
{
    private const int MaxUnusedDraws = 3;
    private const string Subject = "subject";
    private const string Departed = "departed";

    private readonly List<Vector2i> _created = [];

    private KsRenderTargetCache<string> MakeCache()
    {
        var clyde = Pair.Client.ResolveDependency<IClyde>();
        _created.Clear();
        return new KsRenderTargetCache<string>(
            (_, size) =>
            {
                _created.Add(size);
                return clyde.CreateRenderTarget(size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb));
            },
            MaxUnusedDraws);
    }

    [Test]
    public async Task ATargetFollowsTheSizeOfWhatIsDrawnIntoIt()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            using var cache = MakeCache();
            var small = new Vector2i(32, 32);
            var large = new Vector2i(64, 48);

            cache.BeginDraw();
            Assert.That(cache.Resolve(Subject, small, out var first), Is.True);
            cache.BeginDraw();
            Assert.That(cache.Resolve(Subject, small, out var again), Is.True);
            Assert.That(again, Is.SameAs(first), "a target should be kept while the size stays the same");

            cache.BeginDraw();
            Assert.That(cache.Resolve(Subject, large, out var grown), Is.True);
            Assert.That(grown!.Size, Is.EqualTo(large), "something that has grown should not be drawn into its old, smaller target");
            Assert.That(cache.Count, Is.EqualTo(1), "the old target should have been replaced");
        });
    }

    [Test]
    public async Task NothingToDrawAsksForNoTarget()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            using var cache = MakeCache();
            cache.BeginDraw();
            Assert.That(cache.Resolve(Subject, Vector2i.Zero, out _), Is.False, "there is no target for something with no size");
            Assert.That(_created, Is.Empty, "an empty render target was asked for, which the graphics refuse");
        });
    }

    [Test]
    public async Task ATargetGoesOnceUnusedForLongEnough()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            using var cache = MakeCache();
            var size = new Vector2i(32, 32);

            cache.BeginDraw();
            cache.Resolve(Subject, size, out _);
            cache.Resolve(Departed, size, out _);

            for (var draw = 0; draw < MaxUnusedDraws; draw++)
            {
                cache.BeginDraw();
                cache.Resolve(Subject, size, out _);
            }

            Assert.That(cache.Count, Is.EqualTo(2), "a target only just gone unused should be kept");

            cache.BeginDraw();
            Assert.That(cache.Count, Is.EqualTo(1), "the target of something no longer drawn should be let go");

            cache.Resolve(Subject, size, out _);
            Assert.That(_created, Has.Count.EqualTo(2), "the one still drawn every time should have been kept all along");
        });
    }
}
