#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     Where the raid hazard system puts turrets, their console and the signs (mechanism test, on a hand-built
///         facility: a belt corridor with three rooms off it, two belt gates, one onto a turret sector and one onto a
///         sector with none, and a belt room that is only reached through the turret sector).
/// </summary>
/// <remarks>
///     The belt runs along y 12 to 13 from the insertion at its west end. Belt rooms A and B hang off it near the safe
///         gate; room D hangs off it next to the turret gate; room C is at the far end of the turret sector. The turret
///         sector is x 40 and beyond: a corridor, room S1, a one-tile passage, a long corridor, room S2.
/// </remarks>
[TestFixture]
[TestOf(typeof(KsRaidHazardSystem))]
public sealed class KsRaidTurretPlacementTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeTurrets";
    private readonly ProtoId<KsRaidThemePrototype> _themeWithoutTurrets = "KsTestRaidThemeNoTurrets";
    private readonly ProtoId<KsRaidThemePrototype> _themeLit = "KsTestRaidThemeTurretsLit";
    private readonly EntProtoId _lightPrototype = "KsTestTurretPlacementLight";
    private readonly EntProtoId _wallPrototype = "KsTestTurretPlacementWall";
    private readonly EntProtoId _doorPrototype = "AirlockGlass";
    private readonly EntProtoId _warningSign = "KsTestTurretPlacementSignWarning";
    private readonly EntProtoId _directionSign = "KsTestTurretPlacementSignDirection";
    private readonly ProtoId<KsRaidThemePrototype> _themeWarned = "KsTestRaidThemeTurretsWarned";
    private readonly EntProtoId _warningLight = "KsTestTurretPlacementWarningLight";
    private readonly EntProtoId _roomSign = "KsTestTurretPlacementSignRoom";

    private const int Right = 72;
    private const int Top = 34;

    private static readonly Vector2i Insertion = new(1, 12);
    private static readonly Vector2i[] Extractions = [new(2, 13), new(66, 5)];

    // The rooms, in the order they are added to the raid map.
    private const int RoomA = 0;
    private const int RoomB = 1;
    private const int RoomD = 2;
    private const int RoomC = 3;
    private const int RoomS1 = 4;
    private const int RoomS2 = 5;
    private const int RoomZ = 6;
    private const int RoomGateTurrets = 7;
    private const int RoomGateSafe = 8;

    private static readonly Vector2i TurretGateDoorOuter = new(39, 12);
    private static readonly Vector2i TurretGateDoorBelt = new(36, 12);
    private static readonly Vector2i SafeGateDoorBelt = new(20, 11);
    private static readonly Vector2i SafeGateDoorOuter = new(20, 8);

    /// <summary>
    ///     First tile of the turret sector: nothing west of it may hold a turret.
    /// </summary>
    private const int SectorLeft = 40;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTurretPlacementWall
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
  parent: KsRaidTurretLaser
  id: KsTestTurretPlacementTurret
  components:
  - type: HTN
    blackboard:
      RangedRange: !type:Single
        6

- type: entity
  parent: KsRaidTurretConsole
  id: KsTestTurretPlacementConsole

- type: entity
  id: KsTestTurretPlacementSignWarning
  components:
  - type: WallMount
  - type: Transform

- type: entity
  id: KsTestTurretPlacementSignDirection
  components:
  - type: WallMount
  - type: Transform

- type: entity
  id: KsTestTurretPlacementSignRoom
  components:
  - type: WallMount
  - type: Transform

- type: ksRaidTheme
  id: KsTestRaidThemeTurrets
  dungeon: KsTestRaidConfigNarrow
  turretControl:
    console: KsTestTurretPlacementConsole
    warningSign: KsTestTurretPlacementSignWarning
    directionSign: KsTestTurretPlacementSignDirection
    roomSign: KsTestTurretPlacementSignRoom
  zones:
  - {}
  - turrets:
      turret: KsTestTurretPlacementTurret
      minPerGroup: 4
      maxPerGroup: 4
      minSpacing: 4
      clearance: 6
  - {}

# A corridor light on every corridor tile against a wall in the turret zone, where turrets would stand at corners.
- type: entity
  id: KsTestTurretPlacementLight
  components:
  - type: Transform
    anchored: true

- type: entityTable
  id: KsTestTurretPlacementLights
  table: !type:AllSelector
    children:
    - id: KsTestTurretPlacementLight

- type: ksRaidTheme
  id: KsTestRaidThemeTurretsLit
  dungeon: KsTestRaidConfigNarrow
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
  turretControl:
    console: KsTestTurretPlacementConsole
  zones:
  - {}
  - corridorLights: KsTestTurretPlacementLights
    corridorLightSpacing: 1
    turrets:
      turret: KsTestTurretPlacementTurret
      minPerGroup: 4
      maxPerGroup: 4
      minSpacing: 4
      clearance: 6
  - {}

- type: entity
  id: KsTestTurretPlacementWarningLight
  components:
  - type: Transform
  - type: ApcPowerReceiver

- type: ksRaidTheme
  id: KsTestRaidThemeTurretsWarned
  dungeon: KsTestRaidConfigNarrow
  turretControl:
    console: KsTestTurretPlacementConsole
    warningSign: KsTestTurretPlacementSignWarning
    hazardLight: KsTestTurretPlacementWarningLight
  zones:
  - {}
  - turrets:
      turret: KsTestTurretPlacementTurret
      minPerGroup: 4
      maxPerGroup: 4
      minSpacing: 4
      clearance: 6
  - {}

- type: ksRaidTheme
  id: KsTestRaidThemeNoTurrets
  dungeon: KsTestRaidConfigNarrow
  turretControl:
    console: KsTestTurretPlacementConsole
  zones:
  - {}
  - {}
  - {}
";

    private sealed class Facility
    {
        public Entity<KsRaidMapComponent> RaidMap;
        public Entity<MapGridComponent> Grid;
        public HashSet<Vector2i> Walkable = new();
        public HashSet<Vector2i> Doors = new();
    }

    private static void Rectangle(HashSet<Vector2i> tiles, int left, int bottom, int right, int top)
    {
        for (var x = left; x <= right; x++)
        {
            for (var y = bottom; y <= top; y++)
            {
                tiles.Add(new Vector2i(x, y));
            }
        }
    }

    private static KsRaidRoom MakeRoom(
        int left,
        int bottom,
        int right,
        int top,
        int zone,
        KsRaidRoomRole role,
        KsRaidRing ring,
        int sector)
    {
        var room = new KsRaidRoom
        {
            Bounds = new Box2i(left, bottom, right + 1, top + 1),
            Zone = zone,
            Role = role,
            Ring = ring,
            Sector = sector,
        };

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
    ///     A belt gate as the layout records it, from the dungeon's gate: door A outer, onto <paramref name="sector"/>.
    /// </summary>
    private static KsRaidGate BeltGate(int room, int sector, Vector2i outerDoor, Vector2i beltDoor)
    {
        var dungeonGate = new KsDungeonGate(
            room,
            default,
            KsGateWall.Belt,
            -1,
            outerDoor,
            beltDoor,
            new KsDungeonArea(KsDungeonRegion.Outer, sector),
            KsDungeonArea.Belt,
            true);

        return KsRaidLayoutSystem.ToRaidGate(room, dungeonGate);
    }

    private async Task<Facility> Build()
    {
        var testMap = await Pair.CreateTestMap();
        var facility = new Facility { Grid = testMap.Grid };

        // Rooms.
        var rooms = new List<KsRaidRoom>
        {
            MakeRoom(10, 15, 14, 19, 0, KsRaidRoomRole.Outer, KsRaidRing.Belt, -1),
            MakeRoom(24, 15, 28, 19, 0, KsRaidRoomRole.Outer, KsRaidRing.Belt, -1),
            MakeRoom(30, 15, 34, 19, 0, KsRaidRoomRole.Outer, KsRaidRing.Belt, -1),
            MakeRoom(66, 3, 70, 9, 0, KsRaidRoomRole.Outer, KsRaidRing.Belt, -1),
            MakeRoom(48, 9, 51, 15, 1, KsRaidRoomRole.Outer, KsRaidRing.Outer, 0),
            MakeRoom(66, 13, 69, 19, 1, KsRaidRoomRole.Outer, KsRaidRing.Outer, 0),
            MakeRoom(18, 3, 22, 7, 2, KsRaidRoomRole.Outer, KsRaidRing.Outer, 1),
            // Belt gates stand in the belt, in no sector, as the layout makes them; the sector they open on is the gate's.
            MakeRoom(37, 12, 38, 12, 0, KsRaidRoomRole.Gate, KsRaidRing.Belt, -1),
            MakeRoom(20, 9, 20, 10, 0, KsRaidRoomRole.Gate, KsRaidRing.Belt, -1),
        };

        // Everything walkable.
        var floor = new HashSet<Vector2i>();
        Rectangle(floor, 1, 12, 34, 13);                 // belt corridor
        floor.Add(new Vector2i(35, 12));                 // narrows to the gate
        Rectangle(floor, 40, 11, 46, 13);                // turret sector corridor
        Rectangle(floor, 53, 10, 61, 10);                // the one-tile passage
        Rectangle(floor, 62, 4, 64, 32);                 // long corridor
        foreach (var room in rooms)
        {
            floor.UnionWith(room.Tiles);
        }

        var doors = new HashSet<Vector2i>
        {
            new(12, 14), new(26, 14), new(32, 14),       // belt rooms
            TurretGateDoorBelt, TurretGateDoorOuter,
            SafeGateDoorBelt, SafeGateDoorOuter,
            new(47, 12), new(52, 10),                     // room S1
            new(65, 16), new(65, 6),                      // rooms S2 and C
        };

        var walkable = new HashSet<Vector2i>(floor);
        walkable.UnionWith(doors);
        facility.Walkable = walkable;
        facility.Doors = doors;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var raidMapComponent = SEntMan.AddComponent<KsRaidMapComponent>(testMap.MapUid);
            facility.RaidMap = (testMap.MapUid, raidMapComponent);

            for (var x = 0; x <= Right; x++)
            {
                for (var y = 0; y <= Top; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }

            for (var x = 0; x <= Right; x++)
            {
                for (var y = 0; y <= Top; y++)
                {
                    var tile = new Vector2i(x, y);
                    var coordinates = mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile);
                    if (doors.Contains(tile))
                        SEntMan.SpawnAtPosition(_doorPrototype, coordinates);
                    else if (!floor.Contains(tile))
                        SEntMan.SpawnAtPosition(_wallPrototype, coordinates);

                    if (walkable.Contains(tile))
                        raidMapComponent.Distance.Add(tile, 0);
                }
            }

            raidMapComponent.Rooms.AddRange(rooms);
            raidMapComponent.InsertionTiles.Add(Insertion);
            raidMapComponent.ExtractionTiles.AddRange(Extractions);
            raidMapComponent.Sectors.Add(new KsRaidSector { Zone = 1 });
            raidMapComponent.Sectors[0].Rooms.AddRange([RoomS1, RoomS2]);
            raidMapComponent.Sectors.Add(new KsRaidSector { Zone = 2 });
            raidMapComponent.Sectors[1].Rooms.Add(RoomZ);
            raidMapComponent.Gates.Add(BeltGate(RoomGateTurrets, sector: 0, TurretGateDoorOuter, TurretGateDoorBelt));
            raidMapComponent.Gates.Add(BeltGate(RoomGateSafe, sector: 1, SafeGateDoorOuter, SafeGateDoorBelt));
        });

        await Pair.RunTicksSync(2);
        return facility;
    }

    /// <summary>
    ///     Steps by foot, over walkable tiles, from the given tiles, with <paramref name="blocked"/> tiles in the way.
    /// </summary>
    private static Dictionary<Vector2i, int> Walk(
        HashSet<Vector2i> walkable,
        IEnumerable<Vector2i> from,
        HashSet<Vector2i>? blocked = null)
    {
        var steps = new Dictionary<Vector2i, int>();
        var frontier = new Queue<Vector2i>();
        foreach (var tile in from)
        {
            steps[tile] = 0;
            frontier.Enqueue(tile);
        }

        while (frontier.TryDequeue(out var tile))
        {
            foreach (var offset in new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
            {
                var next = tile + offset;
                if (!walkable.Contains(next) || (blocked?.Contains(next) ?? false) || steps.ContainsKey(next))
                    continue;

                steps[next] = steps[tile] + 1;
                frontier.Enqueue(next);
            }
        }

        return steps;
    }

    private Vector2i TileOf(Facility facility, EntityUid uid)
    {
        return SEntMan.System<SharedMapSystem>().TileIndicesFor(
            facility.Grid.Owner,
            facility.Grid.Comp,
            SComp<TransformComponent>(uid).Coordinates);
    }

    /// <summary>
    ///     Takes the facility's map away, so the next seed's is the only one there.
    /// </summary>
    private async Task Remove(Facility facility)
    {
        await Server.WaitPost(() => SEntMan.DeleteEntity(facility.RaidMap.Owner));
    }

    private async Task Place(Facility facility, ProtoId<KsRaidThemePrototype> themeId, int seed)
    {
        var theme = Server.ProtoMan.Index(themeId);
        await Server.WaitPost(() =>
        {
            SEntMan.System<KsRaidHazardSystem>().Place(facility.RaidMap, facility.Grid, theme, new System.Random(seed));
        });
    }

    [Test]
    public async Task TurretsKeepClear()
    {
        var theme = Server.ProtoMan.Index(_theme);
        var settings = theme.Zones[1].Turrets!;
        var clearance = 0f;
        await Server.WaitPost(() =>
        {
            var range = Server.ProtoMan.Index(settings.Turret).TryComp<HTNComponent>(out var npcComponent, SEntMan.ComponentFactory)
                ? npcComponent.Blackboard.GetValueOrDefault<float>("RangedRange", SEntMan)
                : 0f;
            Assert.That(range, Is.GreaterThan(0f), "precondition: the test turret has a range");
            clearance = Math.Max(settings.Clearance, range + 4f);
        });

        for (var seed = 0; seed < 10; seed++)
        {
            var facility = await Build();
            await Place(facility, _theme, seed);

            await Server.WaitAssertion(() =>
            {
                var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                var turretTiles = hazard.Turrets.Select(turret => TileOf(facility, turret)).ToList();
                var fixtures = Extractions.Append(Insertion).ToList();
                var reachBefore = Walk(facility.Walkable, [Insertion]);

                Assert.That(clearance, Is.GreaterThan(settings.Clearance), "precondition: the turret's range, not the data, sets the clearance here");
                Assert.That(turretTiles, Has.Count.EqualTo(settings.MinPerGroup), $"seed {seed}: the zone's count, from its data");
                Assert.That(turretTiles, Is.Unique, $"seed {seed}");

                foreach (var tile in turretTiles)
                {
                    Assert.Multiple(() =>
                    {
                        Assert.That(tile.X, Is.GreaterThanOrEqualTo(SectorLeft), $"seed {seed}: turret {tile} outside the turret sector");
                        Assert.That(facility.Doors, Does.Not.Contain(tile), $"seed {seed}: turret {tile} in a doorway");
                        Assert.That(facility.Walkable, Does.Contain(tile), $"seed {seed}: turret {tile} off the floor");
                        Assert.That(hazard.ReservedTiles, Does.Contain(tile), $"seed {seed}: turret {tile} not reserved");
                        foreach (var fixture in fixtures)
                        {
                            Assert.That((new Vector2(tile.X, tile.Y) - new Vector2(fixture.X, fixture.Y)).Length(), Is.GreaterThan(clearance), $"seed {seed}: turret {tile} within {clearance} of {fixture}");
                        }
                    });
                }

                for (var first = 0; first < turretTiles.Count; first++)
                {
                    for (var second = first + 1; second < turretTiles.Count; second++)
                    {
                        var apart = Math.Max(Math.Abs(turretTiles[first].X - turretTiles[second].X), Math.Abs(turretTiles[first].Y - turretTiles[second].Y));
                        Assert.That(apart, Is.GreaterThanOrEqualTo(settings.MinSpacing), $"seed {seed}: turrets {turretTiles[first]} and {turretTiles[second]} too close");
                    }
                }

                var reachAfter = Walk(facility.Walkable, [Insertion], new HashSet<Vector2i>(turretTiles));
                var missing = reachBefore.Keys.Where(tile => !turretTiles.Contains(tile) && !reachAfter.ContainsKey(tile)).ToList();
                Assert.That(missing, Is.Empty, $"seed {seed}: turrets {string.Join(", ", turretTiles)} cut off tiles");
            });

            await Remove(facility);
        }
    }

    /// <summary>
    ///     Corridor lights, hung before the hazards as a raid does, keep their tiles: no turret stands on one.
    /// </summary>
    [Test]
    public async Task TurretsKeepOffCorridorLights()
    {
        var theme = Server.ProtoMan.Index(_themeLit);
        for (var seed = 0; seed < 10; seed++)
        {
            var facility = await Build();
            await Server.WaitPost(() =>
            {
                SEntMan.System<Content.Server._KS14.Extraction.Power.KsRaidPowerSystem>().PlaceCorridorLights(facility.RaidMap, facility.Grid, theme, new System.Random(seed));
            });

            await Place(facility, _themeLit, seed);

            await Server.WaitAssertion(() =>
            {
                var lightTiles = SEntMan.AllEntities<MetaDataComponent>()
                    .Where(entity => entity.Comp.EntityPrototype?.ID == _lightPrototype.Id)
                    .Select(entity => TileOf(facility, entity.Owner))
                    .ToHashSet();
                var turretTiles = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner).Turrets.Select(turret => TileOf(facility, turret)).ToList();

                Assert.That(lightTiles, Is.Not.Empty, $"seed {seed}: setup: no corridor light was hung");
                Assert.That(turretTiles, Is.Not.Empty, $"seed {seed}: setup: no turret was placed");
                foreach (var tile in turretTiles)
                {
                    Assert.That(lightTiles, Does.Not.Contain(tile), $"seed {seed}: a turret stands on the corridor light at {tile}");
                }
            });

            await Remove(facility);
        }
    }

    [Test]
    public async Task OneConsoleWhenTurrets()
    {
        var theme = Server.ProtoMan.Index(_theme);
        var turretCount = theme.Zones[1].Turrets!.MinPerGroup;

        for (var seed = 0; seed < 10; seed++)
        {
            var facility = await Build();
            await Place(facility, _theme, seed);

            await Server.WaitAssertion(() =>
            {
                var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                var consoles = SEntMan.AllEntities<KsRaidTurretConsoleComponent>().ToList();
                Assert.That(consoles, Has.Count.EqualTo(1), $"seed {seed}: one console");
                var console = consoles[0];
                Assert.That(hazard.Console, Is.EqualTo(console.Owner), $"seed {seed}");
                Assert.That(hazard.Turrets, Has.Count.EqualTo(turretCount), $"seed {seed}");

                // In a belt room that is not reached only through the turret sector.
                Assert.That(hazard.ControlRoom, Is.AnyOf(RoomA, RoomB), $"seed {seed}: the control room");
                var room = facility.RaidMap.Comp.Rooms[hazard.ControlRoom];
                Assert.That(room.Hazard & KsRaidRoomHazard.ControlRoom, Is.EqualTo(KsRaidRoomHazard.ControlRoom), $"seed {seed}");

                var consoleTile = TileOf(facility, console.Owner);
                var front = new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) }
                    .Select(offset => consoleTile + offset)
                    .Where(tile => room.Tiles.Contains(tile))
                    .ToList();
                Assert.That(front, Has.Count.EqualTo(1), $"seed {seed}: the console is on the wall of the control room");
                Assert.That(Walk(facility.Walkable, [Insertion]), Does.ContainKey(front[0]), $"seed {seed}: reachable from the insertion");

                // Every turret answers to it, and it to every turret.
                Assert.That(console.Comp.Turrets, Is.EquivalentTo(hazard.Turrets), $"seed {seed}");
                foreach (var turret in hazard.Turrets)
                {
                    Assert.That(SComp<KsRaidTurretComponent>(turret).Console, Is.EqualTo(console.Owner), $"seed {seed}");
                }
            });

            await Remove(facility);
        }

        // A theme with no turret zone has no turrets and no console.
        var plain = await Build();
        await Place(plain, _themeWithoutTurrets, 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.AllEntities<KsRaidTurretConsoleComponent>().ToList(), Is.Empty);
            Assert.That(SEntMan.AllEntities<KsRaidTurretComponent>().ToList(), Is.Empty);
            Assert.That(SComp<KsRaidHazardComponent>(plain.RaidMap.Owner).ControlRoom, Is.EqualTo(-1));
        });
    }

    [Test]
    public async Task SignsPointHome()
    {
        for (var seed = 0; seed < 10; seed++)
        {
            var facility = await Build();
            await Place(facility, _theme, seed);

            await Server.WaitAssertion(() =>
            {
                var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                var controlRoom = facility.RaidMap.Comp.Rooms[hazard.ControlRoom];
                var steps = Walk(facility.Walkable, controlRoom.Tiles);

                var signs = new Dictionary<string, List<(Vector2i Tile, Angle Rotation)>>
                {
                    [_warningSign] = new(),
                    [_directionSign] = new(),
                    [_roomSign] = new(),
                };

                var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out var metaData, out var transformComponent))
                {
                    if (metaData.EntityPrototype is { } prototype && signs.TryGetValue(prototype.ID, out var list))
                        list.Add((TileOf(facility, uid), transformComponent.LocalRotation));
                }

                // Beside the door they stand for, and the walk they name takes one step nearer the console.
                Vector2i? DoorBeside(Vector2i tile) => new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) }
                    .Select(offset => tile + offset)
                    .Cast<Vector2i?>()
                    .FirstOrDefault(neighbour => facility.Doors.Contains(neighbour!.Value));

                var arrows = signs[_directionSign];
                Assert.That(arrows, Has.Count.EqualTo(2), $"seed {seed}: an arrow at each belt gate");
                foreach (var doorTile in new[] { TurretGateDoorBelt, SafeGateDoorBelt })
                {
                    var arrow = arrows.Where(candidate => DoorBeside(candidate.Tile) == doorTile).ToList();
                    Assert.That(arrow, Has.Count.EqualTo(1), $"seed {seed}: one arrow beside the belt door {doorTile}");

                    var vector = arrow[0].Rotation.ToVec();
                    var step = new Vector2i((int) MathF.Round(vector.X), (int) MathF.Round(vector.Y));
                    var next = doorTile + step;
                    Assert.That(steps, Does.ContainKey(next), $"seed {seed}: the arrow at {doorTile} points off the walk");
                    Assert.That(steps[next], Is.EqualTo(steps[doorTile] - 1), $"seed {seed}: the arrow at {doorTile} points {step}, away from the console");
                }

                // A laser warning at the door out of the belt into the turret sector, on the side it is entered from.
                Assert.That(signs[_warningSign].Select(warning => DoorBeside(warning.Tile)), Does.Contain((Vector2i?) TurretGateDoorOuter), $"seed {seed}: warning at the turret gate");

                // The control room's own doors are marked.
                var roomDoors = facility.Doors
                    .Where(door => new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) }.Any(offset => controlRoom.Tiles.Contains(door + offset)))
                    .ToList();
                Assert.That(roomDoors, Is.Not.Empty);
                foreach (var door in roomDoors)
                {
                    Assert.That(signs[_roomSign].Select(sign => DoorBeside(sign.Tile)), Does.Contain((Vector2i?) door), $"seed {seed}: a sign beside the control room door {door}");
                }

                Assert.That(signs[_roomSign], Has.Count.EqualTo(roomDoors.Count), $"seed {seed}: no room sign elsewhere");
            });

            await Remove(facility);
        }
    }

    /// <summary>
    ///     Each door with a warning sign has its hazard lights at its jambs, on free tiles against a wall, and nothing
    ///         else gets one.
    /// </summary>
    [Test]
    public async Task WarningSignsGetHazardLights()
    {
        var facility = await Build();
        await Place(facility, _themeWarned, 1);

        await Server.WaitAssertion(() =>
        {
            var warnings = new List<Vector2i>();
            var lights = new List<Vector2i>();
            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
            while (query.MoveNext(out var uid, out var metaData))
            {
                if (metaData.EntityPrototype?.ID == _warningSign.Id)
                    warnings.Add(TileOf(facility, uid));
                else if (metaData.EntityPrototype?.ID == _warningLight.Id)
                    lights.Add(TileOf(facility, uid));
            }

            var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(facility.Grid);
            Assert.That(warnings, Is.Not.Empty, "precondition: the doors into the turret sector are signed");
            // A warning sign hangs beside its door; the door's lights hang at its jambs, at most one on each side.
            var warnedDoors = facility.Doors.Where(door => warnings.Exists(warning => KsTileMath.Chebyshev(warning, door) <= 1)).ToList();
            Assert.That(lights, Is.Not.Empty, "the warned doors get lights");
            Assert.That(lights, Has.Count.LessThanOrEqualTo(2 * warnedDoors.Count), "at most one light per side of each warned door");
            foreach (var light in lights)
            {
                Assert.That(
                    warnedDoors.Exists(door => KsTileMath.Chebyshev(door, light) <= KsRaidHazardLightSystem.JambReach),
                    Is.True,
                    $"the light at {light} should be at a jamb of a warned door");
                Assert.That(KsRaidTileSystem.TryGetWallSide(tiles, light, out _, KsRaidTileFlags.Wall), Is.True, $"the light at {light} should hang against a wall");
            }
        });

        await Remove(facility);
    }
}
