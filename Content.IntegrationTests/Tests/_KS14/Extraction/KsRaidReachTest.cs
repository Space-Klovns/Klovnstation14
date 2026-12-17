#nullable enable
using System.Collections.Generic;
using Content.Server._KS14.Extraction.Generation;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The shared flood fill on hand-drawn tile maps: steps by foot round a wall, and whether taking a room's tiles cuts
///         the rest of the map off.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidReach))]
public sealed class KsRaidReachTest
{
    /// <summary>
    ///     Reads a map drawn top row first: '.' is walkable, '#' is not, and a letter is a walkable tile remembered by
    ///         name. The bottom row is y = 0.
    /// </summary>
    private static HashSet<Vector2i> Draw(string[] rows, out Dictionary<char, Vector2i> named)
    {
        var walkable = new HashSet<Vector2i>();
        named = new Dictionary<char, Vector2i>();
        for (var row = 0; row < rows.Length; row++)
        {
            var y = rows.Length - 1 - row;
            for (var x = 0; x < rows[row].Length; x++)
            {
                var symbol = rows[row][x];
                if (symbol == '#')
                    continue;

                var tile = new Vector2i(x, y);
                walkable.Add(tile);
                if (symbol != '.')
                    named[symbol] = tile;
            }
        }

        return walkable;
    }

    [Test]
    public void TestFirstReachedStopsAtTheNearestTarget()
    {
        var walkable = Draw(
            [
                "S.#..",
                "..#.F",
                ".....",
                "##.##",
                "U.#.V",
            ],
            out var named);

        var visited = new HashSet<Vector2i>();
        var reached = KsRaidReach.FirstReached(new[] { named['S'] }, walkable.Contains, tile => tile == named['F'] || tile == named['U'], visited, walkable.Count);
        var none = KsRaidReach.FirstReached(new[] { named['S'] }, walkable.Contains, _ => false, new HashSet<Vector2i>(), walkable.Count);

        Assert.Multiple(() =>
        {
            Assert.That(reached, Is.EqualTo(named['F']), "F is nearer on foot than the walled-off U");
            Assert.That(visited, Does.Not.Contain(named['V']), "the walk stopped at F, short of the far tile V");
            Assert.That(none, Is.Null);
        });
    }

    [Test]
    public void TestFirstReachedCountsASourceAsReached()
    {
        var walkable = new HashSet<Vector2i> { Vector2i.Zero };

        var reached = KsRaidReach.FirstReached(new[] { Vector2i.Zero }, walkable.Contains, tile => tile == Vector2i.Zero, new HashSet<Vector2i>(), walkable.Count);

        Assert.That(reached, Is.EqualTo(Vector2i.Zero));
    }

    [Test]
    public void TestWalkingDistanceGoesRoundWalls()
    {
        var walkable = Draw(
            [
                "S.#..",
                "..#.F",
                ".....",
                "##.##",
                "U.#.V",
            ],
            out var named);

        var distance = KsRaidReach.WalkingDistance(new[] { named['S'] }, walkable.Contains, walkable.Count);

        Assert.Multiple(() =>
        {
            Assert.That(distance[named['S']], Is.Zero, "the source is no steps from itself");
            // Down two, right four (round the wall's foot), up one.
            Assert.That(distance[named['F']], Is.EqualTo(7), "the walk goes round the wall, not through it");
            Assert.That(distance.ContainsKey(named['U']), Is.False, "a tile walled off from the source is not reached");
            Assert.That(distance.ContainsKey(named['V']), Is.False, "a tile walled off from the source is not reached");
            Assert.That(distance.ContainsKey(new Vector2i(2, 4)), Is.False, "a wall is never stepped on");
        });

        var fromBoth = KsRaidReach.WalkingDistance(new[] { named['S'], named['F'] }, walkable.Contains, walkable.Count);
        Assert.That(fromBoth[new Vector2i(3, 4)], Is.EqualTo(2), "each tile counts from the nearest source");
    }

    [Test]
    public void TestSourceCountsEvenWhenNotWalkable()
    {
        var walkable = Draw(["#.."], out _);
        var wall = new Vector2i(0, 0);

        var distance = KsRaidReach.WalkingDistance(new[] { wall }, walkable.Contains, walkable.Count);

        Assert.That(distance, Is.EquivalentTo(new Dictionary<Vector2i, int>
        {
            [wall] = 0,
            [new Vector2i(1, 0)] = 1,
            [new Vector2i(2, 0)] = 2,
        }), "callers filter their own starts; the fill starts from every source it is given");
    }

    [Test]
    public void TestTakingTheOnlyWayCutsOff()
    {
        // Two rooms joined by a one-tile doorway D, and a side alcove A off the near room.
        var walkable = Draw(
            [
                "...#...",
                "I..D..R",
                "...#...",
                "#A#####",
            ],
            out var named);

        var nothingTaken = new HashSet<Vector2i>();
        var before = KsRaidReach.WalkingDistance(new[] { named['I'] }, walkable.Contains, walkable.Count);
        Assert.That(before.ContainsKey(named['R']), Is.True, "the far room can be walked to while nothing is taken");

        var doorway = new HashSet<Vector2i> { named['D'] };
        var withoutDoorway = KsRaidReach.WalkingDistance(new[] { named['I'] }, tile => walkable.Contains(tile) && !doorway.Contains(tile), walkable.Count);
        Assert.That(KsRaidReach.CutsOff(before.Keys, doorway, withoutDoorway), Is.True,
            "taking the only doorway cuts the far room off");

        var alcove = new HashSet<Vector2i> { named['A'] };
        var withoutAlcove = KsRaidReach.WalkingDistance(new[] { named['I'] }, tile => walkable.Contains(tile) && !alcove.Contains(tile), walkable.Count);
        Assert.That(KsRaidReach.CutsOff(before.Keys, alcove, withoutAlcove), Is.False,
            "taking a dead-end alcove cuts nothing else off: the taken tiles themselves do not count");

        Assert.That(KsRaidReach.CutsOff(before.Keys, nothingTaken, before), Is.False, "a walk never cuts itself off");
    }

    [Test]
    public void TestWalkStopsAtItsCap()
    {
        // A predicate that never says no would fill the plane forever; the cap stops it.
        const int cap = 20;
        var source = new Vector2i(0, 0);
#if DEBUG
        Assert.Throws<DebugAssertException>(() => KsRaidReach.WalkingDistance(new[] { source }, _ => true, cap),
            "a walk past its cap is a bug in the caller's walkability, and says so in Debug");
#else
        var walk = KsRaidReach.WalkingDistance(new[] { source }, _ => true, cap);
        Assert.That(walk, Has.Count.EqualTo(cap + 1), "the walk stops at the source and its cap's worth of tiles");
#endif

        var bounded = Draw(["....."], out _);
        var exact = KsRaidReach.WalkingDistance(new[] { source }, bounded.Contains, bounded.Count - 1);
        Assert.That(exact, Has.Count.EqualTo(bounded.Count), "a walk stepping onto exactly its cap of tiles past the source is not cut short");
    }
}
