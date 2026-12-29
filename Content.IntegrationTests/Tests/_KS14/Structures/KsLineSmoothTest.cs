#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Structures;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Structures;

/// <summary>
///     Line-joined structures show, per axis, the wire where the line runs on both ways and only the capping post where
///         it ends, never a post over a wire; a lone piece shows a post at each end.
/// </summary>
[TestFixture]
[TestOf(typeof(KsLineSmoothSystem))]
public sealed class KsLineSmoothTest : GameTest
{
    private readonly EntProtoId _piece = "KsTestLineSmoothPiece";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestLineSmoothPiece
  components:
  - type: Transform
    anchored: true
  - type: Sprite
    sprite: _KS14/Structures/barbed_wire.rsi
    layers:
    - state: wire
      map: [ ""wireVertical"" ]
    - state: wire
      map: [ ""wireHorizontal"" ]
    - state: post
      map: [ ""postNorth"" ]
    - state: post
      map: [ ""postSouth"" ]
    - state: post
      map: [ ""postEast"" ]
    - state: post
      map: [ ""postWest"" ]
  - type: KsLineSmooth
    key: test
";

    private static readonly string[] Layers = ["wireVertical", "wireHorizontal", "postNorth", "postSouth", "postEast", "postWest"];

    /// <summary>
    ///     Spawns a piece on each of <paramref name="tiles"/> and returns the layers shown on the piece at
    ///         <paramref name="inspected"/>, as the client draws it.
    /// </summary>
    /// <param name="destroyed">A piece to delete once they have all been drawn, or null.</param>
    private async Task<HashSet<string>> ShownLayers(Vector2i[] tiles, Vector2i inspected, Vector2i? destroyed = null)
    {
        var testMap = await Pair.CreateTestMap();
        var serverUids = new Dictionary<Vector2i, EntityUid>();

        await Server.WaitPost(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            foreach (var tile in tiles)
            {
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, tile, testMap.Tile.Tile);
                serverUids[tile] = SSpawnAtPosition(_piece, new EntityCoordinates(testMap.Grid, tile.X + 0.5f, tile.Y + 0.5f));
            }
        });
        await Pair.RunTicksSync(5);

        if (destroyed is { } destroyedTile)
        {
            await Server.WaitPost(() => Server.EntMan.DeleteEntity(serverUids[destroyedTile]));
            await Pair.RunTicksSync(5);
        }

        var shown = new HashSet<string>();
        await Client.WaitAssertion(() =>
        {
            var clientUid = ToClientUid(serverUids[inspected]);
            var spriteComponent = CComp<SpriteComponent>(clientUid);
            var spriteSystem = Client.System<SpriteSystem>();
            foreach (var layer in Layers)
            {
                Assert.That(spriteSystem.LayerMapTryGet((clientUid, spriteComponent), layer, out var index, logMissing: false), $"the piece has no {layer} layer");
                if (spriteComponent[index].Visible)
                    shown.Add(layer);
            }
        });

        return shown;
    }

    [Test]
    public async Task PostsAndWireFollowTheNeighbours()
    {
        Vector2i middle = new(0, 0), north = new(0, 1), south = new(0, -1), east = new(1, 0), west = new(-1, 0);

        // Spawned facing south, so a lone piece runs north to south.
        await AssertShown("a lone piece", [middle], middle, ["postNorth", "postSouth"]);
        await AssertShown("the middle of a line", [south, middle, north], middle, ["wireVertical"]);
        // Its neighbour is to the south: the post capping a line that runs south, and no wire under it.
        await AssertShown("the north end of a line", [middle, north], north, ["postSouth"]);
        await AssertShown("a corner", [middle, north, east], middle, ["postNorth", "postEast"]);
        await AssertShown("a T that runs on north and south", [middle, north, south, east], middle, ["wireVertical", "postEast"]);
        await AssertShown("a cross", [middle, north, south, east, west], middle, ["wireVertical", "wireHorizontal"]);

        // A piece cut out of a line leaves its neighbours capped where it was, not still reaching for it.
        await AssertShown("the middle of a line, with the north piece gone", [south, middle, north], middle, ["postSouth"], destroyed: north);
        await AssertShown("the north end, cut off from the line", [south, middle, north], north, ["postNorth", "postSouth"], destroyed: middle);
    }

    private async Task AssertShown(string description, Vector2i[] tiles, Vector2i inspected, string[] expected, Vector2i? destroyed = null)
    {
        Assert.That(await ShownLayers(tiles, inspected, destroyed), Is.EquivalentTo(expected), description);
    }

    /// <summary>
    ///     A layer's offset turns with the entity, so one placed facing east must have its grid offset turned back:
    ///         two pixels east of centre stays two pixels east, whichever way the piece faces.
    /// </summary>
    [TestCase(0f)]
    [TestCase(90f)]
    [TestCase(180f)]
    [TestCase(270f)]
    public void LayerOffsetsStayAlongTheGrid(float degrees)
    {
        var rotation = Angle.FromDegrees(degrees);
        var gridPixels = new System.Numerics.Vector2(2f, 0f);
        var local = KsLineSmoothSystem.GetLocalOffset(rotation, gridPixels);
        var world = rotation.RotateVec(local) * EyeManager.PixelsPerMeter;
        Assert.That(world.X, Is.EqualTo(gridPixels.X).Within(0.001f));
        Assert.That(world.Y, Is.EqualTo(gridPixels.Y).Within(0.001f));
    }

    [TestCase(Direction.South, Direction.South, SpriteComponent.DirectionOffset.None)]
    [TestCase(Direction.South, Direction.North, SpriteComponent.DirectionOffset.Flip)]
    [TestCase(Direction.North, Direction.East, SpriteComponent.DirectionOffset.Clockwise)]
    [TestCase(Direction.North, Direction.West, SpriteComponent.DirectionOffset.CounterClockwise)]
    [TestCase(Direction.East, Direction.South, SpriteComponent.DirectionOffset.Clockwise)]
    public void LayersAreTurnedToTheirOwnDirection(Direction facing, Direction direction, SpriteComponent.DirectionOffset expected)
    {
        Assert.That(KsLineSmoothSystem.GetDirOffset(facing, direction), Is.EqualTo(expected));
    }
}
