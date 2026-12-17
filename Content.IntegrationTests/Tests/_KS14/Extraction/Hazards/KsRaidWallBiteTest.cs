using System.Collections.Generic;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The wall a fissure bites at its ends (mechanism test, on a hand-made room): a wall with the void behind it is
///         bitten, but not one that carries a console, a sign or a switch.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidBreachSystem))]
public sealed class KsRaidWallBiteTest
{
    private static readonly Vector2i EastWall = new(5, 2);
    private static readonly Vector2i WestWall = new(-1, 2);

    private static List<Vector2i> Bite(HashSet<Vector2i> mountedWalls)
    {
        var roomTiles = new HashSet<Vector2i>();
        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>();
        for (var x = 0; x < 5; x++)
        {
            for (var y = 0; y < 5; y++)
            {
                roomTiles.Add(new Vector2i(x, y));
                tiles[new Vector2i(x, y)] = KsRaidTileFlags.Free;
            }
        }

        // A wall column either side, and void past it.
        for (var y = 1; y <= 3; y++)
        {
            tiles[new Vector2i(-1, y)] = KsRaidTileFlags.Blocked;
            tiles[new Vector2i(5, y)] = KsRaidTileFlags.Blocked;
        }

        var fissure = new List<KsFissureSpan>();
        for (var column = 0; column < 5; column++)
        {
            fissure.Add(new KsFissureSpan(column, 2, 2));
        }

        return KsRaidBreachSystem.GetWallBites(new KsRaidMapComponent(), roomTiles, tiles, mountedWalls, rowsAlongX: true, fissure);
    }

    [Test]
    public void AWallWithNothingMountedIsBitten()
    {
        Assert.That(Bite(new HashSet<Vector2i>()), Is.EquivalentTo(new[] { WestWall, EastWall }));
    }

    [Test]
    public void AWallCarryingAMountIsLeftStanding()
    {
        Assert.That(Bite(new HashSet<Vector2i> { EastWall }), Is.EquivalentTo(new[] { WestWall }));
    }
}
