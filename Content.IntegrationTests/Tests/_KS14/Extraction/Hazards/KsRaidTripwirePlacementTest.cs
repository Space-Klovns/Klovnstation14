#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     Where the raid hazard system puts tripwires (mechanism test, on a hand-built facility: a long passage as wide
///         as the test post's beam and one a tile narrower, walled in, with a room at the end): the posts stand
///         at an end of a section exactly as wide as the beam and face its far end, none in the narrower passage,
///         the room or near the insertion, they keep their spacing, and their beams are reserved.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidHazardSystem))]
public sealed class KsRaidTripwirePlacementTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeTripwires";
    private readonly EntProtoId _postPrototype = "KsTestTripwirePlaced";
    private readonly ProtoId<KsRaidThemePrototype> _lightsTheme = "KsTestRaidThemeTripwireLights";
    private readonly EntProtoId _lightPrototype = "KsTestTripwireHazardLight";
    private readonly EntProtoId _wallPrototype = "KsTestTripwirePlacementWall";

    private const int Right = 40;
    private const int PassageBottom = 1;
    private const int NarrowBottom = 7;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsRaidTripwire
  id: KsTestTripwirePlaced
  components:
  - type: KsTripwire
    length: 3

- type: entity
  id: KsTestTripwirePlacementWall
  components:
  - type: Transform
    anchored: true
  - type: Tag
    tags:
    - Wall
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
  id: KsTestTripwireHazardLight
  components:
  - type: Transform
  - type: ApcPowerReceiver

- type: ksRaidTheme
  id: KsTestRaidThemeTripwireLights
  dungeon: KsTestRaidConfigNarrow
  zones:
  - tripwires:
      tripwire: KsTestTripwirePlaced
      minPerGroup: 3
      maxPerGroup: 3
      minSpacing: 4
      safeDistance: 6
      hazardLight: KsTestTripwireHazardLight

- type: ksRaidTheme
  id: KsTestRaidThemeTripwires
  dungeon: KsTestRaidConfigNarrow
  zones:
  - tripwires:
      tripwire: KsTestTripwirePlaced
      minPerGroup: 3
      maxPerGroup: 3
      minSpacing: 4
      safeDistance: 6
";

    /// <summary>
    ///     The passage is y 1 to 3, the narrow one y 7 to 8, each walled above and below; x runs from 0 to the wall at
    ///         <see cref="Right"/>. The insertion is x 0 and distance is x.
    /// </summary>
    private async Task<(Entity<KsRaidMapComponent> RaidMap, Entity<MapGridComponent> Grid)> Build()
    {
        var testMap = await Pair.CreateTestMap();
        Entity<KsRaidMapComponent> raidMap = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var raidMapComponent = SEntMan.AddComponent<KsRaidMapComponent>(testMap.MapUid);
            raidMap = (testMap.MapUid, raidMapComponent);

            for (var x = 0; x <= Right; x++)
            {
                for (var y = 0; y <= 9; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }

            var floorRows = new HashSet<int> { 1, 2, 3, 7, 8 };
            for (var x = 0; x <= Right; x++)
            {
                for (var y = 0; y <= 9; y++)
                {
                    var tile = new Vector2i(x, y);
                    var wall = x == Right || !floorRows.Contains(y);
                    if (wall)
                        SEntMan.SpawnAtPosition(_wallPrototype, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile));
                    else
                        raidMapComponent.Distance.Add(tile, x);
                }
            }

            // A room at the passage's far end.
            var room = new KsRaidRoom { Bounds = new Box2i(Right - 4, 1, Right, 4), Zone = 0 };
            for (var x = Right - 4; x < Right; x++)
            {
                for (var y = 1; y <= 3; y++)
                {
                    room.Tiles.Add(new Vector2i(x, y));
                }
            }

            raidMapComponent.Rooms.Add(room);
            raidMapComponent.InsertionTiles.Add(new Vector2i(0, 2));
        });

        await Pair.RunTicksSync(2);
        return (raidMap, testMap.Grid);
    }

    [Test]
    public async Task PostsStandAtEndsOfSectionsAsWideAsTheirBeam()
    {
        var (raidMap, grid) = await Build();
        var theme = Server.ProtoMan.Index(_theme);
        var settings = theme.Zones[0].Tripwires!;
        var length = 0;

        await Server.WaitPost(() =>
        {
            length = Server.ProtoMan.Index(_postPrototype).TryComp<KsTripwireComponent>(out var tripwireComponent, SEntMan.ComponentFactory)
                ? tripwireComponent.Length
                : 0;
            SEntMan.System<KsRaidHazardSystem>().Place(raidMap, grid, theme, new System.Random(7));
        });

        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(raidMap.Owner);
            var reservedTiles = hazard.ReservedTiles;
            var mapSystem = SEntMan.System<SharedMapSystem>();
            Assert.That(length, Is.GreaterThan(1), "precondition: the test post has a beam");
            Assert.That(hazard.Tripwires, Has.Count.EqualTo(settings.MinPerGroup), "the passage has room for as many as the zone asks");

            var beamOf = new List<List<Vector2i>>();
            foreach (var postUid in hazard.Tripwires)
            {
                var transformComponent = SComp<TransformComponent>(postUid);
                var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
                var direction = transformComponent.LocalRotation.RotateVec(new Vector2(0f, -1f));
                var step = new Vector2i((int) MathF.Round(direction.X), (int) MathF.Round(direction.Y));
                var beam = Enumerable.Range(0, length).Select(index => tile + step * index).ToList();
                beamOf.Add(beam);

                Assert.Multiple(() =>
                {
                    Assert.That(transformComponent.Anchored, Is.True, "a post should be anchored");
                    Assert.That(step, Is.AnyOf(new Vector2i(0, 1), new Vector2i(0, -1)), "the beam should run across the passage");
                    Assert.That(beam.Select(beamTile => beamTile.Y), Is.EquivalentTo(Enumerable.Range(PassageBottom, length)), "the beam should span the passage wall to wall, with the post at one end");
                    Assert.That(beam.All(beamTile => beamTile.X > settings.SafeDistance && beamTile.X < Right - 4), Is.True, "no beam should start near the insertion or in the room");
                    Assert.That(beam.All(beamTile => reservedTiles.Contains(beamTile)), Is.True, "the beam's tiles should be reserved");
                });
            }

            for (var first = 0; first < beamOf.Count; first++)
            {
                for (var second = first + 1; second < beamOf.Count; second++)
                {
                    var apart = Math.Abs(beamOf[first][0].X - beamOf[second][0].X);
                    Assert.That(apart, Is.GreaterThanOrEqualTo(settings.MinSpacing), "posts should keep their spacing");
                }
            }
        });
    }

    /// <summary>
    ///     A tripwire theme that names a hazard light hangs one on each side of every beam, up and down the passage,
    ///         each against a wall and off the beam.
    /// </summary>
    [Test]
    public async Task EveryBeamHasALightOnBothSides()
    {
        var (raidMap, grid) = await Build();
        var theme = Server.ProtoMan.Index(_lightsTheme);
        await Server.WaitPost(() => SEntMan.System<KsRaidHazardSystem>().Place(raidMap, grid, theme, new System.Random(7)));

        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(raidMap.Owner);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var lightXs = new List<int>();
            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out _, out var metaDataComponent, out var transformComponent))
            {
                if (metaDataComponent.EntityPrototype?.ID == _lightPrototype.Id)
                    lightXs.Add(mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates).X);
            }

            Assert.That(hazard.Tripwires, Is.Not.Empty, "precondition: tripwires were placed");
            foreach (var postUid in hazard.Tripwires)
            {
                var beamX = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, SComp<TransformComponent>(postUid).Coordinates).X;
                Assert.That(lightXs.Exists(x => x < beamX && beamX - x <= 2 * KsRaidHazardLightSystem.MountReach), Is.True, $"a light up the passage from the beam at x {beamX}");
                Assert.That(lightXs.Exists(x => x > beamX && x - beamX <= 2 * KsRaidHazardLightSystem.MountReach), Is.True, $"a light down the passage from the beam at x {beamX}");
            }
        });
    }
}
