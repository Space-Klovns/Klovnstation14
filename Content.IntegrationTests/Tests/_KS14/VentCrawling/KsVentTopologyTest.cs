using System.Collections.Generic;
using System.Numerics;
using Content.Shared._KS14.VentCrawling;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.VentCrawling;

/// <summary>
/// Finding and following routes through a graph of pipes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsVentTopology))]
public sealed class KsVentTopologyTest
{
    /// <summary>
    /// A square with its corners numbered from the bottom left, and a dead end above the last one. The edges are listed so
    /// that the route through the higher corner is met first.
    /// </summary>
    private static KsVentTopology MakeSquare() => new()
    {
        Vertices = [new Vector2i(0, 0), new Vector2i(4, 0), new Vector2i(0, 4), new Vector2i(4, 4), new Vector2i(4, 7)],
        Edges =
        [
            new KsVentEdge(0, 2, 4f),
            new KsVentEdge(2, 3, 4f),
            new KsVentEdge(1, 3, 4f),
            new KsVentEdge(0, 1, 4f),
            new KsVentEdge(3, 4, 3f),
        ],
    };

    [Test]
    public void EqualRoutesGoThroughTheLowestVertex()
    {
        var path = new List<int>();
        Assert.That(MakeSquare().TryFindPath(new KsVentLocation(0, 0f), 3, path), Is.True);
        Assert.That(path, Is.EqualTo(new[] { 0, 1, 3 }));
    }

    [Test]
    public void ARouteFromTheMiddleOfAPipeTakesItsNearerEnd()
    {
        var path = new List<int>();
        Assert.That(MakeSquare().TryFindPath(new KsVentLocation(0, 3f), 4, path), Is.True);
        Assert.That(path, Is.EqualTo(new[] { 2, 3, 4 }));
    }

    [Test]
    public void FollowingARouteTurnsWithIt()
    {
        var topology = MakeSquare();
        var origin = new KsVentLocation(0, 3f);
        var path = new List<int> { 2, 3, 1 };
        Assert.Multiple(() =>
        {
            Assert.That(topology.GetPosition(topology.Follow(origin, path, 0f, out _)), Is.EqualTo(new Vector2(0.5f, 3.5f)));
            Assert.That(topology.GetPosition(topology.Follow(origin, path, 2f, out _)), Is.EqualTo(new Vector2(1.5f, 4.5f)));
            Assert.That(topology.GetPosition(topology.Follow(origin, path, 7f, out var early)), Is.EqualTo(new Vector2(4.5f, 2.5f)));
            Assert.That(early, Is.False);
            Assert.That(topology.GetPosition(topology.Follow(origin, path, 50f, out var arrived)), Is.EqualTo(new Vector2(4.5f, 0.5f)));
            Assert.That(arrived, Is.True);
        });
    }
}
