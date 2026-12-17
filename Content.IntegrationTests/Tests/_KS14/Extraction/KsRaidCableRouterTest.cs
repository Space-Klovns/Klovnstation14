#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Where raid cable runs in a corridor, on hand-built tile maps: down the middle of a wide one, and never through
///         a wall while floor gets there.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidCableRouter))]
public sealed class KsRaidCableRouterTest
{
    private const int Length = 24;

    /// <summary>A corridor along x with <paramref name="width"/> open rows (1..width) between two wall rows.</summary>
    private static Dictionary<Vector2i, KsRaidTileFlags> BuildCorridor(int width)
    {
        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>();
        for (var x = 0; x < Length; x++)
        {
            for (var y = 0; y <= width + 1; y++)
            {
                tiles[new Vector2i(x, y)] = y == 0 || y == width + 1 ? KsRaidTileFlags.Blocked : KsRaidTileFlags.None;
            }
        }

        return tiles;
    }

    private static List<Vector2i> Route(Dictionary<Vector2i, KsRaidTileFlags> tiles, int startRow, int endRow)
    {
        var start = new Vector2i(0, startRow);
        var end = new Vector2i(Length - 1, endRow);
        var found = KsRaidCableRouter.TryFindRun(
            tiles,
            [end],
            [start],
            [],
            out var path,
            KsRaidCableRouter.GetWallDistances(tiles));
        Assert.That(found, Is.True);
        return path;
    }

    private static IEnumerable<int> GetRowsInTheMiddleOfTheRun(List<Vector2i> path)
    {
        return path.Where(tile => tile.X >= 4 && tile.X < Length - 4).Select(tile => tile.Y);
    }

    [Test]
    public void ThreeWideCorridorRunsOnTheMiddleRow()
    {
        var path = Route(BuildCorridor(3), startRow: 1, endRow: 1);
        Assert.That(GetRowsInTheMiddleOfTheRun(path), Is.All.EqualTo(2));
    }

    [Test]
    public void FourWideCorridorRunsOnOneInnerRow()
    {
        var path = Route(BuildCorridor(4), startRow: 1, endRow: 1);
        var rows = GetRowsInTheMiddleOfTheRun(path).Distinct().ToList();
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0], Is.EqualTo(2).Or.EqualTo(3));
    }

    [Test]
    public void RunIsTheSameEveryTime()
    {
        var tiles = BuildCorridor(4);
        var first = Route(tiles, startRow: 1, endRow: 4);
        var second = Route(tiles, startRow: 1, endRow: 4);
        Assert.That(second, Is.EqualTo(first));
    }

    [Test]
    public void WallIsNotCutWhileFloorGoesAround()
    {
        // A wall across a 5-wide corridor with a gap on the far side; the detour is far shorter than twenty tiles.
        var tiles = BuildCorridor(5);
        for (var y = 1; y <= 4; y++)
        {
            tiles[new Vector2i(Length / 2, y)] = KsRaidTileFlags.Blocked;
        }

        var path = Route(tiles, startRow: 3, endRow: 3);
        Assert.That(path.Any(tile => tiles[tile] == KsRaidTileFlags.Blocked), Is.False);
    }

    [Test]
    public void WithoutWallDistancesTheRunIsTheShortestOne()
    {
        var tiles = BuildCorridor(3);
        var found = KsRaidCableRouter.TryFindRun(tiles, [new Vector2i(Length - 1, 1)], [new Vector2i(0, 1)], [], out var path, wallDistances: null);
        Assert.That(found, Is.True);
        Assert.That(path, Has.Count.EqualTo(Length - 2));
    }
}
