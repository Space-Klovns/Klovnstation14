#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Shared._KS14.Atmos.HazeEdges;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What whoever is right beside a wall sees of the haze in a room, as many mobs are smaller than a human.
/// </summary>
[TestOf(typeof(KsHazeSight))]
public sealed class KsHazeSightNearWallTests : KsHazeMeshTestBase
{
    private const int RoomSize = 5;

    /// <summary>
    ///     A closed room full of haze, from the first tile up.
    /// </summary>
    /// <returns>Its walls.</returns>
    private Vector2i[] CreateRoom()
    {
        var walls = new List<Vector2i>();
        for (var x = -1; x <= RoomSize; x++)
        {
            for (var y = -1; y <= RoomSize; y++)
            {
                var tile = new Vector2i(x, y);
                if (x is >= 0 and < RoomSize && y is >= 0 and < RoomSize)
                {
                    SetHaze(tile, Color.Red, 1f);
                    continue;
                }

                AddEdges(tile, KsHazeEdges.Full);
                walls.Add(tile);
            }
        }

        return walls.ToArray();
    }

    /// <param name="direction">Towards the wall that the eye is near.</param>
    /// <param name="along">Tiles from where two tiles of the wall meet.</param>
    [Test]
    public void NothingIsMissingInARoomFromNearItsWall([ValueSource(nameof(Directions))] Vector2i direction, [Values(0.02f, 0.1f, 0.2f)] float distance, [Values(0f, 0.1f, 0.5f)] float along)
    {
        var walls = CreateRoom();
        var all = Over(walls);
        Assert.That(all.Values.Max(), Is.GreaterThan(0.2f), "precondition: there is no haze on the walls");

        var across = new Vector2i(direction.Y, direction.X);
        var middle = new Vector2(RoomSize, RoomSize) / 2f;
        LookFrom(middle + (Vector2)direction * (RoomSize / 2f - distance) + (Vector2)across * (0.5f + along));
        Assert.That(Over(walls), Is.EqualTo(all), $"Haze is missing {distance} tiles from the wall.");
    }

    /// <summary>
    ///     All around is black then, as the engine has it, but there must be no nonsense.
    /// </summary>
    /// <param name="depth">Tiles into the wall. 0 is right against it.</param>
    [Test]
    public void AnEyeInAWallSeesNoHazeOnWalls([Values(0f, 0.001f, 0.5f)] float depth, [Values(2f, 2.5f)] float along)
    {
        var walls = CreateRoom();
        var all = Over(walls);
        LookFrom(new Vector2(along, -depth));
        var shown = Over(walls);
        using (Assert.EnterMultipleScope())
        {
            foreach (var (point, thickness) in shown)
            {
                Assert.That(thickness, depth > 0f ? Is.Zero : Is.InRange(0f, all[point] + 0.001f), $"At {point}.");
            }
        }
    }
}
