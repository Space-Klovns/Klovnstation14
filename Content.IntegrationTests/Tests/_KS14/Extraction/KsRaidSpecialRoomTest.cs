#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Golden;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Security;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A theme's special rooms through the real generation job (mechanism, own themes on the sectored test dungeon; the
///         room is the public turret control room): with turrets the room is there exactly once, in the belt, walkable,
///         its mapped console is the raid's and works every turret, and the raid puts nothing in it or on its door;
///         without turrets it is not asked for; one that cannot be placed costs the attempt, and the last goes on with
///         the console placed as before; a theme without special rooms is laid out as before.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLayoutSystem))]
public sealed class KsRaidSpecialRoomTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private static readonly int[] Seeds = [1, 2, 3, 4];

    private const string TurretZone = @"
  - ring: Outer
    maxSectors: 4
    npcBudgetPerRoom: 2
    npcs:
    - entity: KsTestRaidNpcA
    turrets:
      turret: KsTestSpecialRoomTurret
      minPerGroup: 2
      maxPerGroup: 2
      minSpacing: 4
      clearance: 6
    strays:
      roomChance: 1
      turretClearance: 3
      npcs:
      - entity: KsTestRaidNpcA";

    private const string PlainOuterZone = @"
  - ring: Outer
    maxSectors: 4
    npcBudgetPerRoom: 2
    npcs:
    - entity: KsTestRaidNpcA";

    // Everything the raid adds to a room, in the ring the special room is asked of.
    private const string BusyBeltAndCore = @"
  - ring: Belt
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidNpcA
    loot: KsTestRaidLootTable
    lootRollsPerRoom: 2
    lights: KsTestRaidWorkLights
    lightRollsPerRoom: 2
    reinforcement:
      openingFraction: 0.5
      interval: 6
      groupSize: 2
      stopBeforeEnd: 120
      clearance: 6
      sightRange: 20
      retryDelay: 1
      tilesTried: 60
    tripwires:
      tripwire: KsTestSpecialRoomTripwire
      minPerGroup: 3
      maxPerGroup: 3
      minSpacing: 4
      safeDistance: 0
    hotRooms:
      source: KsRaidHotSource
      loot: KsTestRaidLootTable
      minPerGroup: 1
      maxPerGroup: 2
      minFreeTiles: 1
      hazardLight: KsTestSpecialRoomHazardLight
    breaches:
      minPerGroup: 1
      maxPerGroup: 2
      minDetour: 1
      edgeMarker: KsTestSpecialRoomEdge
      hazardLight: KsTestSpecialRoomHazardLight
    passageSecurity:
      gate: KsTestSpecialRoomGate
      chance: 1
      minSpacing: 0
      safeDistance: 0
      checkpointChance: 1
      rows: { min: 2, max: 2 }
      doorways: { min: 6, max: 6 }
      hazardLight: KsTestSpecialRoomHazardLight
  - ring: Core";

    private const string ThemeHead = @"
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  npcSafeDistance: 0
  maxNpcs: 400
  turretControl:
    console: KsTestSpecialRoomFallbackConsole
    warningSign: KsTestSpecialRoomSign
    directionSign: KsTestSpecialRoomSign
    hazardLight: KsTestSpecialRoomHazardLight";

    private const string ControlRoomRequest = @"
  specialRooms:
  - room: KsRaidTurretControlRoom
    ring: Belt
    when: Turrets";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsRaidTurretLaser
  id: KsTestSpecialRoomTurret

# A console of its own: the one the raid falls back to placing, told apart from the room's mapped one.
- type: entity
  parent: KsRaidTurretConsole
  id: KsTestSpecialRoomFallbackConsole

- type: entity
  id: KsTestSpecialRoomSign
  components:
  - type: WallMount
  - type: Transform

- type: entity
  id: KsTestSpecialRoomHazardLight
  components:
  - type: Transform
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
  - type: LitOnPowered

- type: entity
  parent: KsRaidTripwire
  id: KsTestSpecialRoomTripwire

- type: entity
  id: KsTestSpecialRoomGate
  components:
  - type: Transform
    anchored: true

- type: entity
  id: KsTestSpecialRoomEdge
  components:
  - type: Transform
    anchored: true

# Fits no slot of the test dungeon's belt, whose rects are at most 7 by 7: never placed.
- type: dungeonRoom
  id: KsTestSpecialRoomTooBig
  size: 9,9
  atlas: /Maps/_KS14/Extraction/Dungeon/special_rooms.yml
  offset: 0,0

- type: ksRaidTheme
  id: KsTestRaidThemeSpecialRoom" + ThemeHead + ControlRoomRequest + @"
  zones:" + TurretZone + BusyBeltAndCore + @"

- type: ksRaidTheme
  id: KsTestRaidThemeSpecialRoomNoTurrets" + ThemeHead + ControlRoomRequest + @"
  zones:" + PlainOuterZone + BusyBeltAndCore + @"

- type: ksRaidTheme
  id: KsTestRaidThemeSpecialRoomNoneAsked" + ThemeHead + @"
  zones:" + PlainOuterZone + BusyBeltAndCore + @"

- type: ksRaidTheme
  id: KsTestRaidThemeSpecialRoomTurretsOnly" + ThemeHead + @"
  zones:" + TurretZone + BusyBeltAndCore + @"

- type: ksRaidTheme
  id: KsTestRaidThemeSpecialRoomTooBig" + ThemeHead + @"
  generationAttempts: 2
  specialRooms:
  - room: KsTestSpecialRoomTooBig
    ring: Belt
  zones:" + TurretZone + BusyBeltAndCore + @"
";

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeSpecialRoom";
    private readonly ProtoId<KsRaidThemePrototype> _noTurretsTheme = "KsTestRaidThemeSpecialRoomNoTurrets";
    private readonly ProtoId<KsRaidThemePrototype> _noneAskedTheme = "KsTestRaidThemeSpecialRoomNoneAsked";
    private readonly ProtoId<KsRaidThemePrototype> _turretsOnlyTheme = "KsTestRaidThemeSpecialRoomTurretsOnly";
    private readonly ProtoId<KsRaidThemePrototype> _tooBigTheme = "KsTestRaidThemeSpecialRoomTooBig";
    private readonly ProtoId<DungeonRoomPrototype> _controlRoom = "KsRaidTurretControlRoom";
    private readonly ProtoId<DungeonRoomPrototype> _tooBigRoom = "KsTestSpecialRoomTooBig";
    private readonly EntProtoId _fallbackConsole = "KsTestSpecialRoomFallbackConsole";
    private readonly EntProtoId _extractionPoint = "KsTestGoldenBeacon";

    // Everything the raid can place that this test's own prototypes name, spelled out: a prefix would also match whatever
    // the dungeon puts in or at a room (its doors and windows), which the raid did not add.
    private static readonly HashSet<string> RaidPrototypes =
    [
        "KsRaidHotSource", "KsTestRaidNpcA", "KsTestRaidLoot", "KsTestRaidWorkLight", "KsTestGoldenBeacon",
        "KsTestSpecialRoomTurret", "KsTestSpecialRoomFallbackConsole", "KsTestSpecialRoomSign", "KsTestSpecialRoomHazardLight",
        "KsTestSpecialRoomTripwire", "KsTestSpecialRoomGate", "KsTestSpecialRoomEdge",
    ];

    // What the busy belt is sure to get somewhere on every seed.
    private static readonly string[] PlacedSomewhere =
        ["KsTestRaidNpcA", "KsTestRaidLoot", "KsTestRaidWorkLight", "KsTestSpecialRoomTurret", "KsTestSpecialRoomGate", "KsTestGoldenBeacon"];

    private async Task<EntityUid?> Generate(ProtoId<KsRaidThemePrototype> themeId, int seed)
    {
        var job = await KsRaidGoldenGeneration.RunJob(Pair, SProtoMan.Index(themeId), _extractionPoint, seed);
        return job.Result;
    }

    private async Task Delete(EntityUid mapUid)
    {
        await Server.WaitPost(() => SEntMan.DeleteEntity(mapUid));
    }

    private static IEnumerable<Vector2i> TilesOf(Box2i bounds, int margin)
    {
        for (var x = bounds.Left - margin; x <= bounds.Right + margin; x++)
        {
            for (var y = bounds.Bottom - margin; y <= bounds.Top + margin; y++)
            {
                yield return new Vector2i(x, y);
            }
        }
    }

    /// <summary>
    ///     The prototypes of what stands directly on the grid, by tile.
    /// </summary>
    private Dictionary<Vector2i, List<string>> GetPrototypesByTile(Entity<MapGridComponent> grid)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var byTile = new Dictionary<Vector2i, List<string>>();
        var query = SEntMan.AllEntityQueryEnumerator<TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out _, out var transformComponent, out var metaDataComponent))
        {
            if (transformComponent.ParentUid != grid.Owner || metaDataComponent.EntityPrototype is not { } prototype)
                continue;

            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            if (!byTile.TryGetValue(tile, out var prototypes))
                byTile[tile] = prototypes = new List<string>();

            prototypes.Add(prototype.ID);
        }

        return byTile;
    }

    private List<EntityUid> GetConsoles(EntityUid gridUid)
    {
        var consoles = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<KsRaidTurretConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == gridUid)
                consoles.Add(uid);
        }

        return consoles;
    }

    private int CountRoomsOf(KsRaidMapComponent raidMap, ProtoId<DungeonRoomPrototype> template)
    {
        return raidMap.Rooms.Count(room => room.Template == template);
    }

    /// <summary>
    ///     Turrets placed: the control room is there once, in the belt, walkable, with one door; its mapped console is
    ///         the raid's, the map's only one, and works every turret; and nothing the raid places stands in it or on
    ///         its door, nor do its points, fixtures, breaches, hot rooms, arrival rooms or relocations touch it.
    /// </summary>
    [Test]
    public async Task TestControlRoomIsPlacedOnceAndLeftAlone()
    {
        foreach (var seed in Seeds)
        {
            var mapUid = await Generate(_theme, seed);
            Assert.That(mapUid, Is.Not.Null, $"seed {seed}: the raid was generated");

            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid!.Value);
                var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
                var hazard = SComp<KsRaidHazardComponent>(mapUid.Value);
                Assert.That(hazard.Turrets, Is.Not.Empty, $"seed {seed}: precondition: turrets were placed");

                Assert.That(CountRoomsOf(raidMap, _controlRoom), Is.EqualTo(1), $"seed {seed}: exactly one control room");
                Assert.That(raidMap.SpecialRooms, Has.Count.EqualTo(1), $"seed {seed}: one special room recorded");
                var roomIndex = raidMap.SpecialRooms[0];
                var room = raidMap.Rooms[roomIndex];
                Assert.That(room.Template, Is.EqualTo(_controlRoom), $"seed {seed}: the recorded room is the control room");
                Assert.That(room.Ring, Is.EqualTo(KsRaidRing.Belt), $"seed {seed}: in the belt");
                Assert.That(room.Tiles.Exists(raidMap.Distance.ContainsKey), Is.True, $"seed {seed}: walkable from the insertions");

                // The console: the room's own, the raid's, the only one, working every turret.
                Assert.That(hazard.Console, Is.Not.Null, $"seed {seed}: the raid has a console");
                var consoleUid = hazard.Console!.Value;
                var consoleTile = SEntMan.System<SharedMapSystem>().TileIndicesFor(grid.Owner, grid.Comp, SComp<TransformComponent>(consoleUid).Coordinates);
                Assert.That(TilesOf(room.Bounds, 0).Contains(consoleTile), Is.True, $"seed {seed}: the console at {consoleTile} is in the room {room.Bounds}");
                Assert.That(hazard.ControlRoom, Is.EqualTo(roomIndex), $"seed {seed}: the control room is the special room");
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(consoleUid).EntityPrototype?.ID, Is.Not.EqualTo(_fallbackConsole.Id),
                    $"seed {seed}: the mapped console, not a placed one");
                Assert.That(GetConsoles(grid.Owner), Is.EqualTo(new[] { consoleUid }), $"seed {seed}: the only console on the map");
                Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Turrets, Is.EquivalentTo(hazard.Turrets), $"seed {seed}: linked to every turret");

                AssertNothingPlacedIn(seed, raidMap, grid, hazard, roomIndex);
            });

            await Delete(mapUid!.Value);
        }
    }

    private void AssertNothingPlacedIn(int seed, KsRaidMapComponent raidMap, Entity<MapGridComponent> grid, KsRaidHazardComponent hazard, int roomIndex)
    {
        var room = raidMap.Rooms[roomIndex];
        var ring = TilesOf(room.Bounds, 1).ToHashSet();
        var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(grid);
        var doors = ring.Where(tile => (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Door) != 0).ToList();
        Assert.That(doors, Has.Count.EqualTo(1), $"seed {seed}: the room has one door");

        var inside = TilesOf(room.Bounds, 0).Concat(doors).ToHashSet();
        var byTile = GetPrototypesByTile(grid);

        // Preconditions: the raid did place each kind of thing somewhere, so finding none in the room means something.
        var everywhere = byTile.Values.SelectMany(prototypes => prototypes).ToHashSet();
        foreach (var expected in PlacedSomewhere)
        {
            Assert.That(everywhere, Does.Contain(expected), $"seed {seed}: precondition: the raid placed some {expected}");
        }

        Assert.That(hazard.Tripwires, Is.Not.Empty, $"seed {seed}: precondition: tripwires were placed");
        Assert.That(SEntMan.HasComponent<KsRaidSecurityComponent>(raidMap.Owner)
            && SComp<KsRaidSecurityComponent>(raidMap.Owner).Fixtures.Count > 0, Is.True, $"seed {seed}: precondition: gates were placed");
        TestContext.Out.WriteLine($"seed {seed}: attempts {raidMap.Attempts}, hot rooms {hazard.HotRooms.Count}, breaches {hazard.Breaches.Count}, " +
                                  $"fixtures {SComp<KsRaidSecurityComponent>(raidMap.Owner).Fixtures.Count}");
        foreach (var tile in inside)
        {
            if (!byTile.TryGetValue(tile, out var prototypes))
                continue;

            var placed = prototypes.Where(id => RaidPrototypes.Contains(id)).ToList();
            Assert.That(placed, Is.Empty, $"seed {seed}: the raid placed {string.Join(", ", placed)} at {tile} in the control room");
        }

        Assert.That(raidMap.InsertionTiles.Where(ring.Contains), Is.Empty, $"seed {seed}: no insertion in or at the room");
        Assert.That(raidMap.ExtractionTiles.Where(ring.Contains), Is.Empty, $"seed {seed}: no extraction in or at the room");
        Assert.That(hazard.HotRooms, Does.Not.Contain(roomIndex), $"seed {seed}: not a hot room");
        Assert.That(hazard.Breaches.Where(breach => breach.Room == roomIndex || breach.Carved.Concat(breach.Island).Any(ring.Contains)), Is.Empty,
            $"seed {seed}: no breach in or at the room");
        Assert.That(hazard.ReservedTiles.Where(inside.Contains), Is.Empty, $"seed {seed}: no hazard site in the room or on its door");

        if (SEntMan.TryGetComponent<KsRaidSecurityComponent>(raidMap.Owner, out var security))
        {
            Assert.That(security.Fixtures.Where(fixture => fixture.Tiles.Any(ring.Contains)), Is.Empty,
                $"seed {seed}: no gate, row or checkpoint in or at the room");
        }

        if (SEntMan.TryGetComponent<KsRaidReinforcementStateComponent>(raidMap.Owner, out var reinforcement))
        {
            Assert.That(reinforcement.Groups.Values.Where(group => group.Rooms.Contains(room)), Is.Empty, $"seed {seed}: no arrivals into the room");
        }

        var mapQuerySystem = SEntMan.System<KsRaidMapQuerySystem>();
        var mapSystem = SEntMan.System<SharedMapSystem>();
        for (var pick = 0; pick < 20; pick++)
        {
            if (!mapQuerySystem.TryPickRelocationTile(raidMap.Owner, out var coordinates))
                break;

            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, coordinates);
            Assert.That(ring, Does.Not.Contain(tile), $"seed {seed}: a relocation landed at {tile} in the room");
        }
    }

    /// <summary>
    ///     A theme that places no turrets does not ask for the room, and is laid out as the same theme without
    ///         special rooms: their insertions, extractions and zones are the same.
    /// </summary>
    [Test]
    public async Task TestNoTurretsNoRoomAndTheSameLayout()
    {
        foreach (var seed in Seeds)
        {
            var askedUid = await Generate(_noTurretsTheme, seed);
            var plainUid = await Generate(_noneAskedTheme, seed);
            Assert.That(askedUid, Is.Not.Null, $"seed {seed}: the raid was generated");
            Assert.That(plainUid, Is.Not.Null, $"seed {seed}: the plain raid was generated");

            await Server.WaitAssertion(() =>
            {
                var asked = SComp<KsRaidMapComponent>(askedUid!.Value);
                var plain = SComp<KsRaidMapComponent>(plainUid!.Value);
                Assert.That(CountRoomsOf(asked, _controlRoom), Is.Zero, $"seed {seed}: no control room without turrets");
                Assert.That(asked.SpecialRooms, Is.Empty, $"seed {seed}: no special room recorded");
                Assert.That(asked.Attempts, Is.EqualTo(plain.Attempts), $"seed {seed}: the same attempts");
                Assert.That(asked.InsertionTiles, Is.EqualTo(plain.InsertionTiles), $"seed {seed}: the same insertions");
                Assert.That(asked.ExtractionTiles, Is.EqualTo(plain.ExtractionTiles), $"seed {seed}: the same extractions");
                Assert.That(asked.Rooms.Select(room => room.Zone), Is.EqualTo(plain.Rooms.Select(room => room.Zone)), $"seed {seed}: the same zones");
            });

            await Delete(askedUid!.Value);
            await Delete(plainUid!.Value);
        }
    }

    /// <summary>
    ///     A theme with turrets and no special rooms places the console as before: its own console, in a room of the
    ///         belt, working every turret.
    /// </summary>
    [Test]
    public async Task TestWithoutSpecialRoomsTheConsoleIsPlaced()
    {
        foreach (var seed in Seeds)
        {
            var mapUid = await Generate(_turretsOnlyTheme, seed);
            Assert.That(mapUid, Is.Not.Null, $"seed {seed}: the raid was generated");
            await Server.WaitAssertion(() => AssertConsolePlaced(seed, mapUid!.Value));
            await Delete(mapUid!.Value);
        }
    }

    private void AssertConsolePlaced(int seed, EntityUid mapUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var hazard = SComp<KsRaidHazardComponent>(mapUid);
        Assert.That(raidMap.SpecialRooms, Is.Empty, $"seed {seed}: no special room");
        Assert.That(hazard.Turrets, Is.Not.Empty, $"seed {seed}: precondition: turrets were placed");
        Assert.That(hazard.Console, Is.Not.Null, $"seed {seed}: a console was placed");
        var consoleUid = hazard.Console!.Value;
        Assert.That(SEntMan.GetComponent<MetaDataComponent>(consoleUid).EntityPrototype?.ID, Is.EqualTo(_fallbackConsole.Id), $"seed {seed}: the theme's console");
        Assert.That(raidMap.Rooms[hazard.ControlRoom].Ring, Is.EqualTo(KsRaidRing.Belt), $"seed {seed}: in a belt room");
        Assert.That(GetConsoles(raidMap.GridUid), Is.EqualTo(new[] { consoleUid }), $"seed {seed}: the only console");
        Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Turrets, Is.EquivalentTo(hazard.Turrets), $"seed {seed}: linked to every turret");
    }

    /// <summary>
    ///     A room that fits nowhere fails every attempt but the last, which goes on without it: the console is placed
    ///         as for a theme without special rooms.
    /// </summary>
    [Test]
    public async Task TestUnplaceableRoomRetriesThenFallsBack()
    {
        var attempts = SProtoMan.Index(_tooBigTheme).GenerationAttempts;
        foreach (var seed in Seeds)
        {
            var mapUid = await Generate(_tooBigTheme, seed);
            Assert.That(mapUid, Is.Not.Null, $"seed {seed}: the last attempt goes on without the room");
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid!.Value);
                Assert.That(raidMap.Attempts, Is.EqualTo(attempts), $"seed {seed}: every attempt before the last was discarded");
                Assert.That(CountRoomsOf(raidMap, _tooBigRoom), Is.Zero, $"seed {seed}: the room was not placed");
                AssertConsolePlaced(seed, mapUid.Value);
            });
            await Delete(mapUid!.Value);
        }
    }

    /// <summary>
    ///     What makes a placed special room unusable: missing, its door joined to nothing, or not among the rooms
    ///         walked to. Each is an attempt's failure.
    /// </summary>
    [Test]
    public void TestSpecialRoomProblems()
    {
        const int roomIndex = 5;
        var records = new KsRaidDungeonRoomRecords();
        var raidRoomOf = new Dictionary<int, int> { [roomIndex] = 0 };

        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, null, raidRoomOf), Does.Contain("was not placed"), "no records");
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf), Does.Contain("was not placed"), "not among them");

        records.SpecialRooms.Add(new KsDungeonSpecialRoom(roomIndex, _controlRoom));
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf), Is.Null, "placed and walked to");
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, new Dictionary<int, int>()), Does.Contain("cannot be walked to"), "not reached");

        records.Unreachable.Add(roomIndex);
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf), Does.Contain("joined to no corridor"), "door joined to nothing");

        // A room asked for twice, placed once: the second is the one not placed.
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf, occurrence: 1), Does.Contain("was not placed"), "second request");

        var missing = new KsRaidDungeonRoomRecords();
        missing.Missing.Add(_controlRoom);
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, missing, raidRoomOf), Does.Contain("was not placed"), "recorded missing");
    }
}
