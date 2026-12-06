#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.Extraction;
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
///     Breached compartments, on a hand-built facility with its own loot, signs and edge marker. A corridor runs
///         insertion, a room that is the only way on (so no carve may cut it), a long corridor with an extraction
///         point, and a dead-end room with one door at its side. Off the long corridor a loop runs through a second room
///         (so a band across it is a shortcut with a walk round), and the dead end has a doorless end that a band can
///         leave as an island.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidBreachSystem))]
public sealed partial class KsRaidBreachTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeBreach";
    private readonly ProtoId<KsRaidThemePrototype> _themeCutsOnly = "KsTestRaidThemeBreachCuts";
    private readonly ProtoId<KsRaidThemePrototype> _themeIslandsOnly = "KsTestRaidThemeBreachIslands";
    private readonly ProtoId<KsRaidThemePrototype> _themeFarDetour = "KsTestRaidThemeBreachFar";
    private readonly ProtoId<KsRaidThemePrototype> _themeNone = "KsTestRaidThemeBreachNone";
    private readonly EntProtoId _wallPrototype = "KsTestBreachWall";
    private readonly EntProtoId _doorPrototype = "AirlockGlass";
    private readonly EntProtoId _lootPrototype = "KsTestBreachLoot";
    private readonly EntProtoId _signPrototype = "KsTestBreachSign";
    private readonly EntProtoId _clutterPrototype = "KsTestBreachClutter";
    private readonly EntProtoId _itemPrototype = "KsTestBreachItem";
    private readonly EntProtoId _widePrototype = "KsTestBreachWide";

    private const int Right = 54;
    private const int Top = 22;

    // Rooms: the only way on, the one with the loop round it, the dead end.
    private const int RoomThrough = 0;
    private const int RoomLoop = 1;
    private const int RoomDeadEnd = 2;

    private static readonly Vector2i Insertion = new(1, 5);
    private static readonly Vector2i Extraction = new(40, 5);

    private static readonly Vector2i[] Doors =
    [
        new(9, 5), new(21, 5),      // the room in the way
        new(25, 15), new(37, 15),   // the room with the loop
        new(45, 5),                 // the dead end
    ];

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBreachWall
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
  id: KsTestBreachLoot
  components:
  - type: Transform

- type: entity
  id: KsTestBreachItem
  components:
  - type: Transform

- type: entity
  id: KsTestBreachClutter
  components:
  - type: Transform
    anchored: true

# Reaches a tile and more to every side of the tile it stands on.
- type: entity
  id: KsTestBreachWide
  components:
  - type: Transform
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: '-1.4,-1.4,1.4,1.4'
        hard: false

- type: entity
  id: KsTestBreachSign
  components:
  - type: WallMount
  - type: Transform

- type: entity
  id: KsTestBreachEdge
  components:
  - type: Transform
    anchored: true
  - type: NpcTileDanger
    dangers: Void

- type: entityTable
  id: KsTestBreachLootTable
  table: !type:AllSelector
    children:
    - id: KsTestBreachLoot

- type: ksRaidTheme
  id: KsTestRaidThemeBreach
  dungeon: KsTestRaidConfigNarrow
  zones:
  - breaches:
      minPerGroup: 3
      maxPerGroup: 3
      width: 2
      islandLoot: KsTestBreachLootTable
      islandLootRolls: 2
      doorSign: KsTestBreachSign
      edgeMarker: KsTestBreachEdge
      minDetour: 12

- type: ksRaidTheme
  id: KsTestRaidThemeBreachCuts
  dungeon: KsTestRaidConfigNarrow
  zones:
  - breaches:
      minPerGroup: 3
      maxPerGroup: 3
      islandWeight: 0
      islandLoot: KsTestBreachLootTable
      edgeMarker: KsTestBreachEdge
      minDetour: 12

- type: ksRaidTheme
  id: KsTestRaidThemeBreachIslands
  dungeon: KsTestRaidConfigNarrow
  zones:
  - breaches:
      minPerGroup: 3
      maxPerGroup: 3
      cutWeight: 0
      islandLoot: KsTestBreachLootTable
      edgeMarker: KsTestBreachEdge
      minDetour: 12

- type: ksRaidTheme
  id: KsTestRaidThemeBreachFar
  dungeon: KsTestRaidConfigNarrow
  zones:
  - breaches:
      minPerGroup: 3
      maxPerGroup: 3
      edgeMarker: KsTestBreachEdge
      minDetour: 1000

- type: ksRaidTheme
  id: KsTestRaidThemeBreachNone
  dungeon: KsTestRaidConfigNarrow
  zones:
  - {}
";

    private sealed class Facility
    {
        public Entity<KsRaidMapComponent> RaidMap;
        public Entity<MapGridComponent> Grid;

        /// <summary>
        ///     Every tile that could be walked on as built: floor and doors.
        /// </summary>
        public HashSet<Vector2i> Walkable = new();
    }

    private static KsRaidRoom MakeRoom(int left, int bottom, int right, int top)
    {
        var room = new KsRaidRoom
        {
            Bounds = new Box2i(left, bottom, right + 1, top + 1),
            Zone = 0,
            Role = KsRaidRoomRole.Outer,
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

    private static KsRaidRoom MakeRoom(List<Vector2i> tiles)
    {
        var room = new KsRaidRoom
        {
            Bounds = new Box2i(tiles.Min(tile => tile.X), tiles.Min(tile => tile.Y), tiles.Max(tile => tile.X) + 1, tiles.Max(tile => tile.Y) + 1),
            Zone = 0,
            Role = KsRaidRoomRole.Outer,
        };

        room.Tiles.AddRange(tiles);
        return room;
    }

    private static Dictionary<Vector2i, int> Flood(HashSet<Vector2i> walkable, Vector2i source)
    {
        var distance = new Dictionary<Vector2i, int> { [source] = 0 };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(source);
        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (walkable.Contains(next) && distance.TryAdd(next, distance[tile] + 1))
                    queue.Enqueue(next);
            }
        }

        return distance;
    }

    private Task<Facility> Build()
    {
        var rooms = new List<KsRaidRoom>
        {
            MakeRoom(10, 2, 20, 8),     // the only way on
            MakeRoom(26, 12, 36, 18),   // with a loop round it
            MakeRoom(46, 2, 51, 12),    // a dead end, door at its side
        };

        var floor = new HashSet<Vector2i>();
        for (var x = 1; x <= 8; x++)
        {
            floor.Add(new Vector2i(x, 5));
        }

        for (var x = 22; x <= 44; x++)
        {
            floor.Add(new Vector2i(x, 5));
        }

        for (var y = 6; y <= 15; y++)
        {
            floor.Add(new Vector2i(24, y));
            floor.Add(new Vector2i(38, y));
        }

        return Build(rooms, floor, Doors, Right, Top, Insertion, Extraction);
    }

    /// <summary>
    ///     Builds a facility: <paramref name="corridors"/> and the rooms' tiles are floor, <paramref name="doors"/> are
    ///         airlocks, everything else in the rectangle is wall, and the layout is the walk from the insertion.
    /// </summary>
    private async Task<Facility> Build(
        List<KsRaidRoom> rooms,
        HashSet<Vector2i> corridors,
        Vector2i[] doors,
        int right,
        int top,
        Vector2i insertion,
        Vector2i extraction)
    {
        var testMap = await Pair.CreateTestMap();
        var facility = new Facility { Grid = testMap.Grid };

        var floor = new HashSet<Vector2i>(corridors);
        foreach (var room in rooms)
        {
            floor.UnionWith(room.Tiles);
        }

        facility.Walkable = new HashSet<Vector2i>(floor);
        facility.Walkable.UnionWith(doors);

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            testMap.Grid.Comp.CanSplit = false;
            var raidMapComponent = SEntMan.AddComponent<KsRaidMapComponent>(testMap.MapUid);
            facility.RaidMap = (testMap.MapUid, raidMapComponent);

            for (var x = 0; x <= right; x++)
            {
                for (var y = 0; y <= top; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(testMap.Grid, tile, testMap.Tile.Tile);
                    var coordinates = mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile);
                    if (doors.Contains(tile))
                        SEntMan.SpawnAtPosition(_doorPrototype, coordinates);
                    else if (!floor.Contains(tile))
                        SEntMan.SpawnAtPosition(_wallPrototype, coordinates);
                    else if (rooms.Exists(room => room.Tiles.Contains(tile)))
                    {
                        // Clutter to be cleared off the band, and something lying about.
                        SEntMan.SpawnAtPosition(_clutterPrototype, coordinates);
                        SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
                    }
                }
            }

            foreach (var (tile, steps) in Flood(facility.Walkable, insertion))
            {
                raidMapComponent.Distance.Add(tile, steps);
            }

            foreach (var room in rooms)
            {
                room.Distance = room.Tiles.Min(tile => raidMapComponent.Distance[tile]);
            }

            raidMapComponent.Rooms.AddRange(rooms);
            raidMapComponent.InsertionTiles.Add(insertion);
            raidMapComponent.ExtractionTiles.Add(extraction);
        });

        await Pair.RunTicksSync(2);
        return facility;
    }

    private async Task Carve(Facility facility, ProtoId<KsRaidThemePrototype> themeId, int seed)
    {
        await Server.WaitPost(() =>
        {
            var theme = Server.ProtoMan.Index(themeId);
            SEntMan.System<KsRaidBreachSystem>().Carve(facility.RaidMap, facility.Grid, theme, new System.Random(seed));
        });

        await Pair.RunTicksSync(3);
    }

    private async Task Remove(Facility facility)
    {
        await Server.WaitPost(() => SEntMan.DeleteEntity(facility.RaidMap.Owner));
        await Pair.RunTicksSync(2);
    }

    private bool HasFloor(Facility facility, Vector2i tile)
    {
        return SEntMan.System<SharedMapSystem>().TryGetTileRef(facility.Grid.Owner, facility.Grid.Comp, tile, out var tileRef)
            && !tileRef.Tile.IsEmpty;
    }

    /// <summary>
    ///     The tiles that can be walked on now: the facility as built, less what was carved away.
    /// </summary>
    private HashSet<Vector2i> GetWalkableNow(Facility facility)
    {
        return facility.Walkable.Where(tile => HasFloor(facility, tile)).ToHashSet();
    }

    private static HashSet<Vector2i> GetCarved(KsRaidHazardComponent hazard)
    {
        return hazard.Breaches.SelectMany(breach => breach.Carved).ToHashSet();
    }

    private List<Vector2i> GetTilesOf(Facility facility, EntProtoId prototype)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var tiles = new List<Vector2i>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var metaDataComponent, out var transformComponent))
        {
            if (metaDataComponent.EntityPrototype?.ID == prototype.Id)
                tiles.Add(mapSystem.CoordinatesToTile(facility.Grid.Owner, facility.Grid.Comp, transformComponent.Coordinates));
        }

        return tiles;
    }

    /// <summary>
    ///     After a carve of the main facility: nothing that could be walked to is cut off, the carved tiles are gone
    ///         and the grid whole, and the layout matches the map, tile for tile and step for step.
    /// </summary>
    private void AssertLayoutKept(Facility facility, int seed)
    {
        var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
        var raidMap = facility.RaidMap.Comp;
        var carved = GetCarved(hazard);
        var island = hazard.Breaches.SelectMany(breach => breach.Island).ToHashSet();
        var flood = Flood(GetWalkableNow(facility), Insertion);

        Assert.Multiple(() =>
        {
            // The map as it is: everything that could be walked to still can be, bar what was carved or left in the void.
            var cutOff = facility.Walkable.Where(tile => HasFloor(facility, tile) && !island.Contains(tile) && !flood.ContainsKey(tile)).ToList();
            Assert.That(cutOff, Is.Empty, $"seed {seed}: tiles cut off from the insertion");
            Assert.That(flood, Does.ContainKey(Extraction), $"seed {seed}: the extraction point");
            foreach (var door in Doors)
            {
                Assert.That(flood, Does.ContainKey(door), $"seed {seed}: the door at {door}");
            }

            Assert.That(carved.Any(tile => HasFloor(facility, tile)), Is.False, $"seed {seed}: carved tiles are gone from the grid");
            Assert.That(SEntMan.Count<MapGridComponent>(), Is.EqualTo(1), $"seed {seed}: the grid never splits");

            // The layout matches it, tile for tile and step for step.
            var layout = raidMap.Distance.Where(pair => !island.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
            Assert.That(raidMap.Distance.Keys.Any(tile => island.Contains(tile)), Is.False, $"seed {seed}: the island is not on the walk");
            Assert.That(layout, Is.EquivalentTo(flood), $"seed {seed}: the layout's walk is the map's");
            foreach (var room in raidMap.Rooms)
            {
                Assert.That(room.Tiles.All(tile => HasFloor(facility, tile) && raidMap.Distance.ContainsKey(tile)), Is.True, $"seed {seed}: a room tile is carved or off the walk");
                Assert.That(room.Distance, Is.EqualTo(room.Tiles.Min(tile => raidMap.Distance[tile])), $"seed {seed}: the room's distance");
            }

            foreach (var breach in hazard.Breaches)
            {
                var room = raidMap.Rooms[breach.Room];
                Assert.That(room.Hazard & KsRaidRoomHazard.Breached, Is.EqualTo(KsRaidRoomHazard.Breached), $"seed {seed}");
                Assert.That(room.Tiles.Any(tile => breach.Carved.Contains(tile) || breach.Island.Contains(tile)), Is.False, $"seed {seed}: the room has lost the carved tiles");
            }
        });
    }

    [Test]
    public async Task BreachesKeepEverythingReachableAndTheLayoutMatchesTheMap()
    {
        var sawCut = false;
        var sawIsland = false;
        for (var seed = 0; seed < 12; seed++)
        {
            var facility = await Build();
            await Carve(facility, _theme, seed);

            await Server.WaitAssertion(() =>
            {
                var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                var raidMap = facility.RaidMap.Comp;

                sawCut |= hazard.Breaches.Any(breach => breach.Kind == KsRaidBreachKind.Cut);
                sawIsland |= hazard.Breaches.Any(breach => breach.Kind == KsRaidBreachKind.Island);

                Assert.Multiple(() =>
                {
                    Assert.That(
                        hazard.Breaches.Select(breach => breach.Room),
                        Is.EquivalentTo(new[] { RoomLoop, RoomDeadEnd }),
                        $"seed {seed}: the room that is the only way on is never carved, the others each are");

                    AssertLayoutKept(facility, seed);
                    Assert.That(raidMap.Rooms[RoomThrough].Hazard, Is.EqualTo(KsRaidRoomHazard.None), $"seed {seed}");
                });
            });

            await Remove(facility);
        }

        Assert.That(sawCut && sawIsland, Is.True, "over the seeds, both kinds were carved");
    }

    [Test]
    public async Task CarvedBandsAreClearedAndHoldNothing()
    {
        var facility = await Build();
        var clutterBefore = 0;
        await Server.WaitAssertion(() => clutterBefore = GetTilesOf(facility, _clutterPrototype).Count + GetTilesOf(facility, _itemPrototype).Count);

        await Carve(facility, _theme, 4);

        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
            var carved = GetCarved(hazard);
            var mapSystem = SEntMan.System<SharedMapSystem>();

            var hanging = new List<string>();
            var query = SEntMan.AllEntityQueryEnumerator<TransformComponent, MetaDataComponent>();
            while (query.MoveNext(out var uid, out var transformComponent, out var metaDataComponent))
            {
                if (transformComponent.GridUid != facility.Grid.Owner || uid == facility.Grid.Owner)
                    continue;

                var tile = mapSystem.CoordinatesToTile(facility.Grid.Owner, facility.Grid.Comp, transformComponent.Coordinates);
                if (carved.Contains(tile))
                    hanging.Add($"{metaDataComponent.EntityPrototype?.ID} at {tile}");
            }

            var clutterAfter = GetTilesOf(facility, _clutterPrototype).Count + GetTilesOf(facility, _itemPrototype).Count;
            Assert.Multiple(() =>
            {
                Assert.That(carved, Is.Not.Empty);
                Assert.That(hanging, Is.Empty, "nothing is left on the grid over a hole");
                Assert.That(clutterAfter, Is.EqualTo(clutterBefore - 2 * carved.Count), "and nothing else was cleared");
            });
        });

        await Remove(facility);
    }

    /// <summary>
    ///     Only what stands on the band is cleared: a wide thing standing beside it, reaching over it, is kept. The band
    ///         is learnt from one carve and the same carve made again with the wide thing in place.
    /// </summary>
    [Test]
    public async Task AWideThingBesideTheBandIsKept()
    {
        const int seed = 4;
        var first = await Build();
        await Carve(first, _theme, seed);

        var carved = new HashSet<Vector2i>();
        Vector2i? beside = null;
        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(first.RaidMap.Owner);
            carved = GetCarved(hazard);
            Assert.That(carved, Is.Not.Empty, "setup: the carve made no breach");
            foreach (var breach in hazard.Breaches)
            {
                foreach (var tile in first.RaidMap.Comp.Rooms[breach.Room].Tiles)
                {
                    if (beside == null && !carved.Contains(tile) && Neighbours.Any(offset => carved.Contains(tile + offset)))
                        beside = tile;
                }
            }

            Assert.That(beside, Is.Not.Null, "setup: no room tile is left beside the band");
        });

        await Remove(first);

        var second = await Build();
        EntityUid wideUid = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            wideUid = SEntMan.SpawnAtPosition(_widePrototype, mapSystem.GridTileToLocal(second.Grid.Owner, second.Grid.Comp, beside!.Value));
        });

        await Carve(second, _theme, seed);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetCarved(SComp<KsRaidHazardComponent>(second.RaidMap.Owner)), Is.EquivalentTo(carved), "setup: the second carve is not the first");
            Assert.That(SEntMan.Deleted(wideUid), Is.False, $"a wide thing at {beside}, beside the band and reaching over it, was cleared with it");
        });

        await Remove(second);
    }

    [Test]
    public async Task AnIslandHoldsTheLootAndIsReservedAndCutOff()
    {
        var facility = await Build();
        await Carve(facility, _theme, 7);

        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
            var islands = hazard.Breaches.Where(breach => breach.Kind == KsRaidBreachKind.Island).ToList();
            Assert.That(islands, Has.Count.EqualTo(1));

            var island = islands[0].Island;
            var lootRolls = Server.ProtoMan.Index(_theme).Zones[0].Breaches!.IslandLootRolls;
            var loot = GetTilesOf(facility, _lootPrototype);
            Assert.Multiple(() =>
            {
                Assert.That(island, Is.Not.Empty);
                Assert.That(island.All(tile => HasFloor(facility, tile)), Is.True, "the island is floor");
                Assert.That(loot, Has.Count.EqualTo(lootRolls), "the island table's rolls, from its data");
                Assert.That(loot.All(island.Contains), Is.True, "all of it lies on the island");
                Assert.That(loot, Is.Unique);
                Assert.That(hazard.ReservedTiles, Is.SupersetOf(island), "the population keeps off the island");
                Assert.That(facility.RaidMap.Comp.Rooms[islands[0].Room].Tiles.Any(island.Contains), Is.False);
            });
        });

        await Remove(facility);
    }

    [Test]
    public async Task SignsHangBesideTheDoorsOfABreachedRoomOnly()
    {
        var facility = await Build();
        await Carve(facility, _theme, 2);

        await Server.WaitAssertion(() =>
        {
            var signs = GetTilesOf(facility, _signPrototype);
            var breachedDoors = new[] { new Vector2i(25, 15), new Vector2i(37, 15), new Vector2i(45, 5) };
            Assert.Multiple(() =>
            {
                Assert.That(signs, Has.Count.EqualTo(breachedDoors.Length), "a sign at each door of a breached room");
                foreach (var door in breachedDoors)
                {
                    Assert.That(
                        signs.Exists(tile => Math.Abs(tile.X - door.X) + Math.Abs(tile.Y - door.Y) == 1),
                        Is.True,
                        $"a sign beside the door at {door}");
                }
            });
        });

        await Remove(facility);
    }

    [Test]
    public async Task TheRowsAgainstTheVoidAreImpassableToNpcs()
    {
        var facility = await Build();
        await Carve(facility, _theme, 5);

        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
            var carved = GetCarved(hazard);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var pathfindingSystem = SEntMan.System<PathfindingSystem>();

            bool IsVoid(Vector2i tile)
            {
                var coordinates = mapSystem.GridTileToLocal(facility.Grid.Owner, facility.Grid.Comp, tile);
                return (pathfindingSystem.GetDangersAt(coordinates).Posed & NpcTileDangerKind.Void) != 0;
            }

            var edge = new HashSet<Vector2i>();
            foreach (var tile in carved)
            {
                foreach (var offset in Neighbours)
                {
                    var next = tile + offset;
                    if (!carved.Contains(next) && HasFloor(facility, next) && facility.Walkable.Contains(next))
                        edge.Add(next);
                }
            }

            Assert.That(edge, Is.Not.Empty);
            Assert.Multiple(() =>
            {
                foreach (var tile in edge)
                {
                    Assert.That(IsVoid(tile), Is.True, $"the floor at {tile} against the void");
                }

                // Floor that is not at the edge stays walkable: the corridors, and the middle of the rooms.
                foreach (var tile in facility.Walkable.Where(tile => HasFloor(facility, tile) && !edge.Contains(tile)))
                {
                    Assert.That(IsVoid(tile), Is.False, $"the floor at {tile} is not at the edge");
                }
            });
        });

        await Remove(facility);
    }

    [Test]
    public async Task ACutIsOnlyMadeWhereTheWalkRoundIsLongEnough()
    {
        var facility = await Build();
        await Carve(facility, _themeFarDetour, 1);

        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
            Assert.That(hazard.Breaches.Any(breach => breach.Kind == KsRaidBreachKind.Cut), Is.False, "no walk round is that long");
        });

        await Remove(facility);

        var near = await Build();
        await Carve(near, _theme, 1);

        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(near.RaidMap.Owner);
            var settings = Server.ProtoMan.Index(_theme).Zones[0].Breaches!;
            var cut = hazard.Breaches.FirstOrDefault(breach => breach.Kind == KsRaidBreachKind.Cut);
            Assert.That(cut, Is.Not.Null);

            // Both sides of the gap, as the map has them: how far apart on foot, nearest tile to nearest.
            var carved = cut!.Carved.ToHashSet();
            var edge = carved.SelectMany(tile => Neighbours.Select(offset => tile + offset)).Where(tile => !carved.Contains(tile) && HasFloor(near, tile) && near.Walkable.Contains(tile)).ToList();
            var acrossX = carved.Max(tile => tile.X) - carved.Min(tile => tile.X) < carved.Max(tile => tile.Y) - carved.Min(tile => tile.Y);
            var middle = acrossX ? carved.Average(tile => tile.X) : carved.Average(tile => tile.Y);
            var lowSide = edge.FindAll(tile => (acrossX ? tile.X : tile.Y) < middle);
            var highSide = edge.FindAll(tile => (acrossX ? tile.X : tile.Y) > middle);
            var walk = Flood(GetWalkableNow(near), lowSide[0]);
            var apart = highSide.Min(tile => walk[tile]);
            foreach (var tile in lowSide.Skip(1))
            {
                var fromHere = Flood(GetWalkableNow(near), tile);
                apart = Math.Min(apart, highSide.Min(other => fromHere[other]));
            }

            Assert.That(apart, Is.GreaterThanOrEqualTo(settings.MinDetour), "the halves are a walk round apart");
        });

        await Remove(near);
    }

    [Test]
    public async Task TheWeightsDecideTheKind()
    {
        var facility = await Build();
        await Carve(facility, _themeCutsOnly, 3);
        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
            Assert.That(hazard.Breaches.Select(breach => breach.Kind), Is.All.EqualTo(KsRaidBreachKind.Cut));
            Assert.That(hazard.Breaches, Is.Not.Empty);
        });

        await Remove(facility);

        var islands = await Build();
        await Carve(islands, _themeIslandsOnly, 3);
        await Server.WaitAssertion(() =>
        {
            var hazard = SComp<KsRaidHazardComponent>(islands.RaidMap.Owner);
            Assert.That(hazard.Breaches.Select(breach => breach.Kind), Is.All.EqualTo(KsRaidBreachKind.Island));
            Assert.That(hazard.Breaches, Is.Not.Empty);
        });

        await Remove(islands);
    }

    [Test]
    public async Task NothingIsCarvedWhereNobodyAsked()
    {
        var facility = await Build();
        await Carve(facility, _themeNone, 3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsRaidHazardComponent>(facility.RaidMap.Owner), Is.False);
            Assert.That(facility.Walkable.All(tile => HasFloor(facility, tile)), Is.True, "every tile is still there");
            Assert.That(facility.RaidMap.Comp.Rooms.All(room => room.Hazard == KsRaidRoomHazard.None), Is.True);
        });

        await Remove(facility);
    }

    // The ragged facility: rooms as upstream's maps have them, whose rows are never one clean run.
    private const int RaggedRight = 34;
    private const int RaggedTop = 21;
    private const int RaggedRoomPillared = 0;
    private static readonly Vector2i RaggedInsertion = new(1, 5);
    private static readonly Vector2i RaggedExtraction = new(30, 5);
    private static readonly Vector2i[] RaggedDoors = [new(11, 7), new(23, 7)];

    /// <summary>
    ///     A corridor with two dead-end rooms off it, each with one door at the bottom. The first is stepped (its top
    ///         part narrower) with a pillar in the middle, so none of its rows across the doorless end is one run from
    ///         wall to wall. The second has no second door but an archway at its top end, onto a corridor that loops
    ///         back: by its doors its top end is a doorless pocket, yet it can be walked to, so it is no island (a band
    ///         between it and the archway is a cut).
    /// </summary>
    private Task<Facility> BuildRagged()
    {
        var pillared = new List<Vector2i>();
        for (var x = 10; x <= 17; x++)
        {
            for (var y = 8; y <= 16; y++)
            {
                var pillar = x == 13 && y is 11 or 12;
                var stepped = x < 12 && y >= 13;
                if (!pillar && !stepped)
                    pillared.Add(new Vector2i(x, y));
            }
        }

        var archway = new List<Vector2i>();
        for (var x = 22; x <= 24; x++)
        {
            for (var y = 8; y <= 16; y++)
            {
                archway.Add(new Vector2i(x, y));
            }
        }

        var corridors = new HashSet<Vector2i> { new(11, 6), new(23, 6), new(23, 17), new(23, 18) };
        for (var x = 1; x <= 32; x++)
        {
            corridors.Add(new Vector2i(x, 5));
        }

        // The loop from the archway back to the corridor.
        for (var x = 23; x <= 32; x++)
        {
            corridors.Add(new Vector2i(x, 19));
        }

        for (var y = 6; y <= 19; y++)
        {
            corridors.Add(new Vector2i(32, y));
        }

        corridors.Add(new Vector2i(23, 19));
        return Build([MakeRoom(pillared), MakeRoom(archway)], corridors, RaggedDoors, RaggedRight, RaggedTop, RaggedInsertion, RaggedExtraction);
    }

    [Test]
    public async Task RaggedRoomsAreBreachedAndAnIslandIsOnlyReachableAcrossTheGap()
    {
        for (var seed = 0; seed < 6; seed++)
        {
            // Islands only, so the archway room's doorless end is always tried as one.
            var facility = await BuildRagged();
            await Carve(facility, _themeIslandsOnly, seed);

            await Server.WaitAssertion(() =>
            {
                var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                var raidMap = facility.RaidMap.Comp;
                var island = hazard.Breaches.SelectMany(breach => breach.Island).ToHashSet();
                var flood = Flood(GetWalkableNow(facility), RaggedInsertion);
                var carved = GetCarved(hazard);

                Assert.Multiple(() =>
                {
                    Assert.That(
                        hazard.Breaches.Where(breach => breach.Kind == KsRaidBreachKind.Island).Select(breach => breach.Room),
                        Is.EquivalentTo(new[] { RaggedRoomPillared }),
                        $"seed {seed}: the stepped room with the pillar gets an island; the one with the archway none");

                    Assert.That(island.Where(flood.ContainsKey), Is.Empty, $"seed {seed}: the island can only be reached across the gap");
                    Assert.That(island.All(tile => HasFloor(facility, tile)), Is.True, $"seed {seed}: the island is floor");
                    Assert.That(
                        island.Any(tile => carved.Any(band => Math.Abs(band.X - tile.X) + Math.Abs(band.Y - tile.Y) == 1)),
                        Is.True,
                        $"seed {seed}: the island lies against the gap");

                    var cutOff = facility.Walkable.Where(tile => HasFloor(facility, tile) && !island.Contains(tile) && !flood.ContainsKey(tile)).ToList();
                    Assert.That(cutOff, Is.Empty, $"seed {seed}: tiles cut off from the insertion");
                    foreach (var door in RaggedDoors)
                    {
                        Assert.That(flood, Does.ContainKey(door), $"seed {seed}: the door at {door}");
                    }

                    Assert.That(flood, Does.ContainKey(RaggedExtraction), $"seed {seed}: the extraction point");

                    var layout = raidMap.Distance.Where(pair => !island.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
                    Assert.That(layout, Is.EquivalentTo(flood), $"seed {seed}: the layout's walk is the map's");
                });
            });

            await Remove(facility);
        }
    }
}
