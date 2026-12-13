#nullable enable
using System;
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Signs;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Signs;

/// <summary>
///     A door between windows, its approach open floor: with no wall in reach the sign hangs on a window flanking the
///         door; with a wall in reach, however much further than the windows, on the wall.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidWallSignSystem))]
public sealed class KsRaidWallSignTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _wallPrototype = "KsTestSignWall";
    private readonly EntProtoId _windowPrototype = "KsTestSignWindow";
    private readonly EntProtoId _signPrototype = "KsTestSignSign";

    private const int Size = 10;

    // The door, entered from below: its approach is the open floor above it.
    private static readonly Vector2i Door = new(5, 5);
    private static readonly Vector2i Outward = new(0, 1);

    // Within reach beside the approach, three tiles from the first tile out of the door.
    private static readonly Vector2i ReachableWall = new(8, 6);

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestSignWall
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: '-0.5,-0.5,0.5,0.5'
        density: 100
        mask:
        - MobMask
        layer:
        - Impassable
  - type: Tag
    tags:
    - Wall

- type: entity
  id: KsTestSignWindow
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: '-0.5,-0.5,0.5,0.5'
        density: 100
        mask:
        - MobMask
        layer:
        - Impassable
  - type: Tag
    tags:
    - Window

- type: entity
  id: KsTestSignSign
";

    /// <summary>
    ///     Floor over the whole square, the door's row windows either side of it, and a wall where asked. The sign's
    ///         tile, or null if none was hung.
    /// </summary>
    private async Task<Vector2i?> HangSign(bool withWall)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            testMap.Grid.Comp.CanSplit = false;
            for (var x = 0; x <= Size; x++)
            {
                for (var y = 0; y <= Size; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(testMap.Grid, tile, testMap.Tile.Tile);
                    if (y == Door.Y && tile != Door)
                        SEntMan.SpawnAtPosition(_windowPrototype, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile));
                }
            }

            if (withWall)
                SEntMan.SpawnAtPosition(_wallPrototype, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, ReachableWall));
        });

        await Pair.RunTicksSync(2);

        Vector2i? signTile = null;
        await Server.WaitAssertion(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var wallSignSystem = SEntMan.System<KsRaidWallSignSystem>();
            var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid);
            var hung = wallSignSystem.PlaceSign(testMap.Grid, tiles, new HashSet<Vector2i>(), _signPrototype, Door, Outward, arrowRotation: null);

            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out _, out var metaData, out var transform))
            {
                if (metaData.EntityPrototype?.ID == _signPrototype.Id && transform.MapUid == testMap.MapUid)
                    signTile = mapSystem.TileIndicesFor(testMap.Grid.Owner, testMap.Grid.Comp, transform.Coordinates);
            }

            Assert.That(hung, Is.EqualTo(signTile != null), "PlaceSign's answer disagrees with the map");
        });

        await Server.WaitPost(() => SEntMan.DeleteEntity(testMap.MapUid));
        await Pair.RunTicksSync(2);
        return signTile;
    }

    [Test]
    public async Task WithNoWallInReachTheSignHangsOnAFlankingWindow()
    {
        var signTile = await HangSign(withWall: false);
        Assert.That(signTile, Is.Not.Null, "no sign hung by a door between windows");
        Assert.That(signTile!.Value.Y, Is.EqualTo(Door.Y), $"the sign at {signTile} is not on the door's row of windows");
        Assert.That(Math.Abs(signTile.Value.X - Door.X), Is.EqualTo(1), $"the sign at {signTile} does not flank the door");
    }

    [Test]
    public async Task AWallInReachIsPreferredToNearerWindows()
    {
        var signTile = await HangSign(withWall: true);
        Assert.That(signTile, Is.EqualTo(ReachableWall), "the sign did not hang on the wall in reach");
    }
}
