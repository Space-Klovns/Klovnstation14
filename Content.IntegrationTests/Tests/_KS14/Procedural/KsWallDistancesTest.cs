#nullable enable
using System.Collections.Generic;
using Content.Server._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     Wall distances on a hand-built tile set, whatever order its tiles are listed in.
/// </summary>
[TestFixture]
[TestOf(typeof(KsWallDistances))]
public sealed class KsWallDistancesTest
{
    /// <summary>
    ///     A plus of open tiles with a wall at its east arm: the middle is beside the wall, so 1, even with every edge
    ///         tile (also 1) listed before the wall, from which a search seeded in list order would reach it first.
    /// </summary>
    [Test]
    public void FloorBesideAWallIsOneWhenEdgeTilesComeFirst()
    {
        var middle = new Vector2i(1, 1);
        var wall = new Vector2i(2, 1);
        var tiles = new List<Vector2i>
        {
            new(0, 1),
            new(1, 0),
            new(1, 2),
            middle,
            wall,
        };
        var set = new HashSet<Vector2i>(tiles);

        var distances = KsWallDistances.Compute(tiles, set.Contains, tile => tile == wall);

        Assert.That(distances[wall], Is.EqualTo(0), "a wall is 0");
        Assert.That(distances[new Vector2i(0, 1)], Is.EqualTo(1), "an open tile at the set's edge is 1");
        Assert.That(distances[middle], Is.EqualTo(1), "the tile beside the wall should be 1, not 2 by way of an edge tile");
    }
}
