#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     What a hazard light may hang on (mechanism test, on test prototypes): a tile with a table, a machine or any
///         other solid thing beside it is no place for one, a real wall or window (<see cref="KsRaidTileSystem.WallTags"/>)
///         is, and the light goes to the nearest of those within reach.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidHazardLightSystem))]
public sealed class KsRaidHazardLightMountTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMountSolid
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

- type: entity
  id: KsTestMountLight
  components:
  - type: ApcPowerReceiver

- type: entity
  parent: KsTestMountSolid
  id: KsTestMountWall
  components:
  - type: Tag
    tags:
    - Wall

- type: entity
  parent: KsTestMountSolid
  id: KsTestMountWindow
  components:
  - type: Tag
    tags:
    - Window
";

    private readonly EntProtoId _solid = "KsTestMountSolid";
    private readonly EntProtoId _wall = "KsTestMountWall";
    private readonly EntProtoId _light = "KsTestMountLight";
    private readonly EntProtoId _window = "KsTestMountWindow";

    private static readonly Vector2i Anchor = new(0, 0);
    private static readonly Vector2i Table = new(1, 0);
    private static readonly Vector2i FarWall = new(-3, 0);
    private static readonly Vector2i WallSideTile = new(-2, 0);

    private EntityUid Spawn(TestMapData testMap, EntProtoId prototype, Vector2i tile)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        return SEntMan.SpawnAtPosition(prototype, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile));
    }

    private bool TryFind(TestMapData testMap, KsRaidTileFlags wallFlag, out Vector2i mountTile, out Angle rotation)
    {
        var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid);
        return KsRaidTileSystem.TryFindWallMount(
            tiles,
            Anchor,
            KsRaidHazardLightSystem.MountReach,
            new HashSet<Vector2i>(),
            out mountTile,
            out rotation,
            wallFlag);
    }

    [Test]
    public async Task OnlyARealWallOrWindowIsHungOn()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -3; x <= 3; x++)
            {
                for (var y = -3; y <= 3; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }
        });

        await Server.WaitPost(() => Spawn(testMap, _solid, Table));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid);
            Assert.That(KsRaidTileSystem.GetFlags(tiles, Table) & KsRaidTileFlags.Blocked, Is.EqualTo(KsRaidTileFlags.Blocked), "the table stops a mob");
            Assert.That(KsRaidTileSystem.GetFlags(tiles, Table) & KsRaidTileFlags.Wall, Is.EqualTo(KsRaidTileFlags.None), "the table is no wall");
            Assert.That(TryFind(testMap, KsRaidTileFlags.Blocked, out _, out _), Is.True, "control: anything solid counts without the wall flag");
            Assert.That(TryFind(testMap, KsRaidTileFlags.Wall, out _, out _), Is.False, "a table is no place for a hazard light");
        });

        // The next real wall within reach takes it, whichever it is.
        foreach (var wallPrototype in new[] { _wall, _window })
        {
            EntityUid wallUid = default;
            await Server.WaitPost(() => wallUid = Spawn(testMap, wallPrototype, FarWall));
            await Pair.RunTicksSync(2);
            await Server.WaitAssertion(() =>
            {
                Assert.That(TryFind(testMap, KsRaidTileFlags.Wall, out var mountTile, out var rotation), Is.True, $"{wallPrototype} should take a light");
                Assert.That(mountTile, Is.EqualTo(WallSideTile));
                Assert.That(rotation, Is.EqualTo(KsRaidTileSystem.GetWallMountRotation(Direction.West)));
            });

            await Server.WaitPost(() => SEntMan.DeleteEntity(wallUid));
            await Pair.RunTicksSync(2);
        }
    }

    /// <summary>
    ///     A grid of floor with walls at <paramref name="walls"/>, classified. Wall tiles are floor tiles with a wall on them.
    /// </summary>
    private async Task<Dictionary<Vector2i, KsRaidTileFlags>> BuildAsync(TestMapData testMap, params Vector2i[] walls)
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -4; x <= 4; x++)
            {
                for (var y = -4; y <= 4; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }

            foreach (var wall in walls)
            {
                Spawn(testMap, _wall, wall);
            }
        });
        await Pair.RunTicksSync(2);

        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>();
        await Server.WaitPost(() => tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid));
        return tiles;
    }

    private static List<(Vector2i Tile, Angle Rotation)> Mounts(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i[] site,
        int preferredEnd,
        params Vector2i[] sides)
    {
        var axis = KsRaidHazardLightSystem.GetApproachAxis(tiles, site);
        return KsRaidHazardLightSystem.GetJambMounts(tiles, new HashSet<Vector2i>(), site, axis, sides, preferredEnd);
    }

    private static Angle Facing(Direction direction)
    {
        return direction.ToAngle();
    }

    /// <summary>
    ///     A row of two across a gap in a wall that runs along x (y = 0): ONE light per approach side, at the jamb the
    ///         preferred end names, on the approach side against the jamb, facing the approach; both sides mirror it.
    /// </summary>
    [Test]
    public async Task DoorwayGetsOneLightPerSideAtThePreferredJamb()
    {
        var testMap = await Pair.CreateTestMap();
        var tiles = await BuildAsync(testMap, new Vector2i(-2, 0), new Vector2i(-1, 0), new Vector2i(2, 0), new Vector2i(3, 0));
        await Server.WaitAssertion(() =>
        {
            var site = new[] { new Vector2i(0, 0), new Vector2i(1, 0) };
            var first = Mounts(tiles, site, 0, new Vector2i(0, 1));
            Assert.That(first.Select(m => m.Tile), Is.EqualTo(new[] { new Vector2i(-1, 1) }), "one light, at the first jamb");
            Assert.That(first.All(m => m.Rotation.EqualsApprox(Facing(Direction.North))), Is.True, "facing the approach");

            var last = Mounts(tiles, site, 1, new Vector2i(0, 1));
            Assert.That(last.Select(m => m.Tile), Is.EqualTo(new[] { new Vector2i(2, 1) }), "one light, at the last jamb");

            var both = Mounts(tiles, site, 0, new Vector2i(0, 1), new Vector2i(0, -1));
            Assert.That(both.Select(m => m.Tile), Is.EquivalentTo(new[] { new Vector2i(-1, 1), new Vector2i(2, -1) }), "one per side, on opposite jambs");
            Assert.That(both.Where(m => m.Tile.Y < 0).All(m => m.Rotation.EqualsApprox(Facing(Direction.South))), Is.True, "the far side faces its own approach");
        });
    }

    /// <summary>
    ///     A single tile in a corridor along y (walls at x = -1 and 1): each jamb is a wall with a wall past it on the approach
    ///         side, so the light goes on the floor beside the row's end, against that wall, facing the opening.
    /// </summary>
    [Test]
    public async Task CorridorJambsGetALightAtTheRowEndFacingTheOpening()
    {
        var testMap = await Pair.CreateTestMap();
        var walls = new List<Vector2i>();
        for (var y = -4; y <= 4; y++)
        {
            walls.Add(new Vector2i(-1, y));
            walls.Add(new Vector2i(1, y));
        }

        var tiles = await BuildAsync(testMap, walls.ToArray());
        await Server.WaitAssertion(() =>
        {
            var site = new[] { new Vector2i(0, 0) };
            var west = Mounts(tiles, site, 0, new Vector2i(0, 1));
            Assert.That(west, Has.Count.EqualTo(1), "one light for the side");
            Assert.That(west[0].Tile, Is.EqualTo(new Vector2i(0, 1)), "on the floor tile of the corridor, by the wall");
            Assert.That(west[0].Rotation.EqualsApprox(Facing(Direction.East)), Is.True, "the west jamb's light faces east, into the opening");

            var east = Mounts(tiles, site, 1, new Vector2i(0, 1));
            Assert.That(east, Has.Count.EqualTo(1));
            Assert.That(east[0].Rotation.EqualsApprox(Facing(Direction.West)), Is.True, "the east jamb's light faces west");
        });
    }

    /// <summary>
    ///     No wall at a jamb, or nothing to hang on past it: no light, and nothing nearby is searched for.
    /// </summary>
    [Test]
    public async Task NoLightWhereNeitherSpotIsAWall()
    {
        var testMap = await Pair.CreateTestMap();
        // The jamb west of the site is a wall but the tile in front of it is a table (neither floor nor wall); the east
        // jamb is open floor; and a real wall two tiles off is what the old nearest-wall search would have taken.
        var tiles = await BuildAsync(testMap, new Vector2i(-1, 0), new Vector2i(-4, 2));
        await Server.WaitPost(() => Spawn(testMap, _solid, new Vector2i(-1, 1)));
        await Pair.RunTicksSync(2);
        await Server.WaitPost(() => tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Mounts(tiles, [new Vector2i(0, 0)], 0, new Vector2i(0, 1)), Is.Empty);
        });
    }

    /// <summary>
    ///     A site whose jamb spots lie in a room that takes no hazards still gets its lights: a light is no hazard.
    /// </summary>
    [Test]
    public async Task LightsHangInRoomsThatTakeNoHazards()
    {
        var testMap = await Pair.CreateTestMap();
        var tiles = await BuildAsync(testMap, new Vector2i(-1, 0), new Vector2i(1, 0));
        await Server.WaitAssertion(() =>
        {
            var raidMapUid = SEntMan.Spawn();
            var raidMap = SEntMan.AddComponent<KsRaidMapComponent>(raidMapUid);
            raidMap.Rooms.Add(new KsRaidRoom { Bounds = new Box2i(-3, -3, 3, 3), Fill = new KsRoomFill { Hazards = false } });

            var system = SEntMan.System<KsRaidHazardLightSystem>();
            var lights = system.TryPlaceAtSite((raidMapUid, raidMap), testMap.Grid, tiles, _light, [new Vector2i(0, 0)], bothSides: false);
            Assert.That(lights, Has.Count.EqualTo(1), "a light at the site, though the room takes no hazards");
        });
    }

    /// <summary>
    ///     A single-tile gate in open space, in a wall line (walls to its west and east) with a table right north of it:
    ///         its jambs are the walls, so it is approached north-south, though the walkable floor around it (only
    ///         the south side is walkable) would say east-west.
    /// </summary>
    [Test]
    public async Task SingleTileGateInAWallLineTakesItsJambsFromTheWalls()
    {
        var testMap = await Pair.CreateTestMap();
        var tiles = await BuildAsync(testMap, new Vector2i(-1, 0), new Vector2i(1, 0));
        await Server.WaitPost(() => Spawn(testMap, _solid, new Vector2i(0, 1)));
        await Pair.RunTicksSync(2);
        await Server.WaitPost(() => tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid));
        await Server.WaitAssertion(() =>
        {
            var site = new[] { new Vector2i(0, 0) };
            Assert.That(KsRaidHazardLightSystem.GetApproachAxis(tiles, site), Is.EqualTo(new Vector2i(0, 1)));
            Assert.That(Mounts(tiles, site, 0, new Vector2i(0, -1)).Select(m => m.Tile), Is.EqualTo(new[] { new Vector2i(-1, -1) }));
            Assert.That(Mounts(tiles, site, 1, new Vector2i(0, -1)).Select(m => m.Tile), Is.EqualTo(new[] { new Vector2i(1, -1) }));
        });
    }

    /// <summary>
    ///     Successive gates in one raid alternate which jamb carries the light, and a gate with no spot at its
    ///         preferred jamb falls back to the other one. A site between them that gets no light takes no turn.
    /// </summary>
    [Test]
    public async Task SuccessiveGatesAlternateTheirJamb()
    {
        var testMap = await Pair.CreateTestMap();
        // Two single-tile gaps in a wall line along x: gaps at x = -2 and x = 2, walls everywhere else from -4 to 4.
        var walls = Enumerable.Range(-4, 9).Where(x => x != -2 && x != 2).Select(x => new Vector2i(x, 0)).ToArray();
        var tiles = await BuildAsync(testMap, walls);
        await Server.WaitAssertion(() =>
        {
            var raidMapUid = SEntMan.Spawn();
            var raidMap = SEntMan.AddComponent<KsRaidMapComponent>(raidMapUid);
            var system = SEntMan.System<KsRaidHazardLightSystem>();
            var firstGate = system.TryPlaceAtSite((raidMapUid, raidMap), testMap.Grid, tiles, _light, [new Vector2i(-2, 0)], bothSides: false);
            var unlitSite = system.TryPlaceAtSite((raidMapUid, raidMap), testMap.Grid, tiles, _light, [new Vector2i(0, 3)], bothSides: false);
            var secondGate = system.TryPlaceAtSite((raidMapUid, raidMap), testMap.Grid, tiles, _light, [new Vector2i(2, 0)], bothSides: false);
            Assert.That(unlitSite, Is.Empty, "precondition: the site in open floor has no jamb to hang a light on");
            Assert.That(firstGate, Has.Count.EqualTo(1));
            Assert.That(secondGate, Has.Count.EqualTo(1));
            Assert.That(firstGate[0].X, Is.EqualTo(-3), "the first gate's light is at its first jamb");
            Assert.That(secondGate[0].X, Is.EqualTo(3), "the second lit gate's light is at its last jamb, the unlit site between taking no turn");
        });
    }
}
