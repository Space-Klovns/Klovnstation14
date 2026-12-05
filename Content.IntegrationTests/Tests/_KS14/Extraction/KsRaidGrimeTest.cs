#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Dressing;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.Decals;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Maps;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Grime on a hand-built facility of two rooms joined by a corridor, each its own zone, the first asking for grime
///         and the second not: dirt on every floor tile of the first zone (rooms and corridors), burn marks at their
///         density, nothing on its walls, its lattice or the second zone.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidGrimeSystem))]
public sealed class KsRaidGrimeTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeGrime";
    private readonly ProtoId<KsRaidThemePrototype> _themeNone = "KsTestRaidThemeGrimeNone";
    private readonly EntProtoId _wallPrototype = "KsTestGrimeWall";
    private static readonly ProtoId<ContentTileDefinition> LatticeTile = "Lattice";

    // The ids the theme below scatters; a burn mark is any of the first.
    private static readonly string[] BurntDecals = ["burnt1", "burnt2"];
    private const string DirtDecal = "DirtLight";

    private const int Right = 40;
    private const int Top = 20;
    private static readonly Vector2i Lattice = new(5, 5);

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestGrimeWall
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

- type: ksRaidTheme
  id: KsTestRaidThemeGrime
  dungeon: KsTestRaidConfigNarrow
  zones:
  - grime:
      decals:
      - burnt1
      - burnt2
      density: 0.3
      dirtDecals:
      - DirtLight
      dirtDensity: 1
  - {}

- type: ksRaidTheme
  id: KsTestRaidThemeGrimeNone
  dungeon: KsTestRaidConfigNarrow
  zones:
  - {}
  - {}
";

    private static KsRaidRoom MakeRoom(int left, int bottom, int right, int top, int zone)
    {
        var room = new KsRaidRoom { Bounds = new Box2i(left, bottom, right + 1, top + 1), Zone = zone, Role = KsRaidRoomRole.Outer };
        for (var x = left; x <= right; x++)
        {
            for (var y = bottom; y <= top; y++)
            {
                room.Tiles.Add(new Vector2i(x, y));
            }
        }

        return room;
    }

    /// <summary>
    ///     Two rooms of 15 by 15, zone 0 and zone 1, a corridor between them, walls everywhere else, and one tile of
    ///         lattice in the first room.
    /// </summary>
    private async Task<Entity<KsRaidMapComponent>> Build(TestMapData testMap)
    {
        var rooms = new List<KsRaidRoom> { MakeRoom(1, 1, 15, 15, zone: 0), MakeRoom(25, 1, 39, 15, zone: 1) };
        var floor = rooms.SelectMany(room => room.Tiles).ToHashSet();
        for (var x = 16; x <= 24; x++)
        {
            floor.Add(new Vector2i(x, 8));
        }

        Entity<KsRaidMapComponent> raidMap = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
            testMap.Grid.Comp.CanSplit = false;
            raidMap = (testMap.MapUid, SEntMan.AddComponent<KsRaidMapComponent>(testMap.MapUid));
            for (var x = 0; x <= Right; x++)
            {
                for (var y = 0; y <= Top; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(testMap.Grid, tile, tile == Lattice ? new Tile(tileDefinitionManager[LatticeTile].TileId) : testMap.Tile.Tile);
                    if (!floor.Contains(tile))
                        SEntMan.SpawnAtPosition(_wallPrototype, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile));
                }
            }

            raidMap.Comp.Rooms.AddRange(rooms);
        });

        await Pair.RunTicksSync(2);
        return raidMap;
    }

    [Test]
    public async Task GrimeCoversTheZoneFloorAtItsDensityAndNothingElse()
    {
        foreach (var themeId in new[] { _theme, _themeNone })
        {
            var testMap = await Pair.CreateTestMap();
            var raidMap = await Build(testMap);

            await Server.WaitAssertion(() =>
            {
                var theme = Server.ProtoMan.Index(themeId);
                SEntMan.System<KsRaidGrimeSystem>().Scatter(raidMap, testMap.Grid, theme, new System.Random(7));

                var raidTileSystem = SEntMan.System<KsRaidTileSystem>();
                var zoneOfTile = raidTileSystem.GetZoneOfTiles(raidMap.Comp, testMap.Grid);
                var flags = raidTileSystem.ClassifyTiles(testMap.Grid);
                var expectedFloor = zoneOfTile
                    .Where(pair => pair.Value == 0 && (flags[pair.Key] & KsRaidTileFlags.Blocked) == 0 && pair.Key != Lattice)
                    .Select(pair => pair.Key)
                    .ToHashSet();

                var burnt = new List<Vector2i>();
                var dirt = new List<Vector2i>();
                var bounds = new Box2(-1, -1, Right + 2, Top + 2);
                foreach (var (_, decal) in SEntMan.System<DecalSystem>().GetDecalsIntersecting(testMap.Grid.Owner, bounds))
                {
                    var tile = new Vector2i((int) System.MathF.Floor(decal.Coordinates.X + 0.01f), (int) System.MathF.Floor(decal.Coordinates.Y + 0.01f));
                    if (BurntDecals.Contains(decal.Id))
                        burnt.Add(tile);
                    else if (decal.Id == DirtDecal)
                        dirt.Add(tile);
                    else
                        Assert.Fail($"an unasked decal {decal.Id} at {tile}");
                }

                Assert.Multiple(() =>
                {
                    if (themeId == _themeNone)
                    {
                        Assert.That(burnt.Concat(dirt), Is.Empty, "grime where nobody asked for it");
                        return;
                    }

                    Assert.That(expectedFloor.Any(tile => tile.Y == 8 && tile.X > 15), Is.True, "setup: part of the corridor is in the first zone");
                    Assert.That(dirt, Is.EquivalentTo(expectedFloor), "dirt at one a tile: every floor tile of the zone, once, and nothing else");

                    // 0.3 of the 230-odd tiles: some 70, give or take 7; allow four times that.
                    var expected = 0.3 * expectedFloor.Count;
                    Assert.That(burnt.Count, Is.InRange(expected - 28, expected + 28), "burn marks at their density");
                    Assert.That(burnt.All(expectedFloor.Contains), Is.True, "burn marks only on the zone's floor");
                    Assert.That(burnt.Distinct().Count(), Is.EqualTo(burnt.Count), "one burn mark a tile at most");
                });
            });

            await Server.WaitPost(() => SEntMan.DeleteEntity(testMap.MapUid));
            await Pair.RunTicksSync(2);
        }
    }
}
