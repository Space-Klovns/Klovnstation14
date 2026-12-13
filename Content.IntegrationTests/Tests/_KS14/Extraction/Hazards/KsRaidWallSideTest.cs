using System.Collections.Generic;
using Content.Server._KS14.Extraction.Generation;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     Which side of a tile a wall fitting hangs on (mechanism test, on hand-made tiles): a tile with something that
///         stops a mob beside it has a wall side; the void past the map's end or a breach, which reads as blocked
///         everywhere else, has none.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidTileSystem))]
public sealed class KsRaidWallSideTest
{
    private static readonly Vector2i Floor = new(0, 0);

    [Test]
    public void ABlockedNeighbourIsAWallSide()
    {
        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>
        {
            [Floor] = KsRaidTileFlags.Free,
            [new Vector2i(1, 0)] = KsRaidTileFlags.Blocked,
        };

        Assert.That(KsRaidTileSystem.TryGetWallSide(tiles, Floor, out var side), Is.True);
        Assert.That(side, Is.EqualTo(Direction.East));
    }

    [Test]
    public void VoidIsNoWall()
    {
        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>
        {
            [Floor] = KsRaidTileFlags.Free,
            [new Vector2i(0, 1)] = KsRaidTileFlags.Free,
        };

        // No tile to the east, west or south, though GetFlags reads each as blocked.
        Assert.That(KsRaidTileSystem.GetFlags(tiles, new Vector2i(1, 0)), Is.EqualTo(KsRaidTileFlags.Blocked));
        Assert.That(KsRaidTileSystem.TryGetWallSide(tiles, Floor, out _), Is.False);
    }
}
