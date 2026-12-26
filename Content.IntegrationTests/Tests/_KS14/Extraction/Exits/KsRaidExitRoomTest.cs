#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Golden;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     An exit kind that is a room (<see cref="Content.Shared._KS14.Extraction.Themes.Exits.KsRaidExitKind.Room"/>): the
///         dungeon is asked for the room, its middle tile is the exit and keeps the exit rules, its pods are the
///         exit's, and its one door is on the south. Content: the module's pod room, on a theme of the test's own.
///         Ignored without the module.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLayoutSystem))]
public sealed class KsRaidExitRoomTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private static readonly int[] Seeds = [1, 2, 3, 4];
    private const int RetireSeeds = 12;

    private const string NearDistance = "  minExtractionDistance: 10\n";
    private const string FarDistance = "  minExtractionDistance: 60\n";

    private const string ThemeHead = @"
  dungeon: KsTestDungeonSectoredPodBay
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  npcSafeDistance: 0
  maxNpcs: 400
  zones:
  - ring: Outer
    maxSectors: 4
  - ring: Belt
  - ring: Core
";

    // The exits: one plain point at least, and the pod room for the rest.
    private const string OneExitRoom = @"
  exits:
    minUnconditional: 1
    conditional: 1
    kinds:
    - prototype: KsRaidEscapePodBay
      room:
        room: KsRaidEscapePodRoom";

    private const string TwoExitRooms = @"
  exits:
    minUnconditional: 1
    conditional: 2
    kinds:
    - prototype: KsRaidEscapePodBay
      room:
        room: KsRaidEscapePodRoom";

    /// <summary>
    ///     Loaded into this test's pair only after the module check: the themes name the module's pod room and bay, so a
    ///         static <c>[TestPrototypes]</c> would break the prototype tests when the module is not checked out.
    /// </summary>
    private const string Prototypes = @"
# The test packs have no rect a 5x5 room with its door on the south fits (its door must open outside the pack, so
# the rect sits on the pack's south edge): this pack has them, and the config is the sectored test dungeon with it.
- type: dungeonRoomPack
  id: KsTestDungeonPackPodBay
  ksOptIn: true
  size: 17,17
  rooms:
  - 0,0,5,5
  - 6,0,11,5
  - 12,0,17,5
  - 0,6,5,17
  - 6,6,11,11
  - 12,6,17,11

- type: dungeonConfig
  id: KsTestDungeonSectoredPodBay
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonSectorPreset
    ksPacks:
    - KsTestDungeonPackTight
    - KsTestDungeonPackWide
    - KsTestDungeonPackBelt
    - KsTestDungeonPackPodBay
  - !type:KsCoreDunGen
    cores:
    - KsTestDungeonCore
    coreRooms:
      tags:
      - KsDungeonCoreGeneric
    fallbackCoreRooms:
      tags:
      - SalvageExperiment
    connectorRooms:
      tags:
      - KsDungeonConnectorGeneric
  - !type:KsSectorDunGen
    gateRooms:
      tags:
      - KsDungeonConnectorGeneric
    minBeltGates: 2
    maxBeltGates: 3
    minBulkheadGates: 1
    maxBulkheadGates: 2
  - !type:KsRoomLinkDunGen
    tile: FloorSteel
    coreTile: FloorBlueCircuit
    maxGap: 5
    linkChance: 1
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:EntranceFlankDunGen
    tile: FloorSteel
    contents: KsTestDungeonWindow
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel

- type: ksRaidTheme
  id: KsTestRaidThemeExitRoom
  extractionCount: 2" + OneExitRoom + ThemeHead + NearDistance + @"

- type: ksRaidTheme
  id: KsTestRaidThemeExitRoomTwice
  extractionCount: 3" + TwoExitRooms + ThemeHead + NearDistance + @"

# The exit distance is more than the pod room can often keep from the insertions.
- type: ksRaidTheme
  id: KsTestRaidThemeExitRoomFar
  extractionCount: 3" + TwoExitRooms + ThemeHead + FarDistance + @"
";

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeExitRoom";
    private readonly ProtoId<KsRaidThemePrototype> _twiceTheme = "KsTestRaidThemeExitRoomTwice";
    private readonly ProtoId<KsRaidThemePrototype> _farTheme = "KsTestRaidThemeExitRoomFar";
    private readonly ProtoId<DungeonRoomPrototype> _podRoom = "KsRaidEscapePodRoom";
    private readonly EntProtoId _extractionPoint = "KsTestGoldenBeacon";

    private static void LoadPrototypes(IPrototypeManager prototypes)
    {
        var changes = new Dictionary<Type, HashSet<string>>();
        prototypes.LoadString(Prototypes, overwrite: true, changed: changes);
        prototypes.ResolveResults();
        prototypes.ReloadPrototypes(changes);
    }

    private async Task<EntityUid> Generate(ProtoId<KsRaidThemePrototype> themeId, int seed)
    {
        if (!SProtoMan.HasIndex(_podRoom))
            Assert.Ignore($"{_podRoom} is module data and the module is not here.");

        if (!SProtoMan.HasIndex(_theme))
            await Server.WaitPost(() => LoadPrototypes(SProtoMan));

        var job = await KsRaidGoldenGeneration.RunJob(Pair, SProtoMan.Index(themeId), _extractionPoint, seed);
        Assert.That(job.Result, Is.Not.Null, $"seed {seed}: the raid was generated");
        return job.Result!.Value;
    }

    private List<KsRaidRoom> GetPodRooms(KsRaidMapComponent raidMap)
    {
        return raidMap.Rooms.FindAll(room => room.Template == _podRoom);
    }

    private KsRaidRoom GetPodRoom(KsRaidMapComponent raidMap, int seed)
    {
        var podRooms = GetPodRooms(raidMap);
        Assert.That(podRooms, Has.Count.EqualTo(1), $"seed {seed}: the pod room is placed");
        return podRooms[0];
    }

    /// <summary>
    ///     The bays standing on the room's tiles.
    /// </summary>
    private List<(EntityUid Uid, KsEscapePodBayComponent Bay, Vector2i Tile)> GetBays(KsRaidMapComponent raidMap, KsRaidRoom room)
    {
        var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var bays = new List<(EntityUid, KsEscapePodBayComponent, Vector2i)>();
        var query = SEntMan.AllEntityQueryEnumerator<KsEscapePodBayComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var bay, out var transformComponent))
        {
            if (transformComponent.ParentUid != grid.Owner)
                continue;

            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            if (room.Tiles.Contains(tile))
                bays.Add((uid, bay, tile));
        }

        return bays;
    }

    /// <summary>
    ///     The room is placed once for the one exit that is a room, its three pods inside, its middle bay the exit and
    ///         the one that speaks, and the exit as far from the insertions as any exit, walkable to from them.
    /// </summary>
    [Test]
    public async Task PodRoomIsPlacedForTheExitWithItsPodsInside()
    {
        foreach (var seed in Seeds)
        {
            var mapUid = await Generate(_theme, seed);
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                var room = GetPodRoom(raidMap, seed);
                Assert.That(room.Tiles, Has.Count.EqualTo(15), $"seed {seed}: 5 by 3 of floor inside its walls");
                Assert.That(raidMap.RoomExitCount, Is.EqualTo(1), $"seed {seed}: the room is one exit");
                Assert.That(raidMap.ExtractionTiles, Has.Count.EqualTo(2), $"seed {seed}: the theme's extraction count, the room counted once");
                Assert.That(room.Tiles, Does.Contain(raidMap.ExtractionTiles[0]), $"seed {seed}: the exit stands in the room");

                var bays = GetBays(raidMap, room);
                Assert.That(bays, Has.Count.EqualTo(3), $"seed {seed}: three pods in the room");
                Assert.That(Math.Min(bays.Select(bay => bay.Tile.X).Distinct().Count(), bays.Select(bay => bay.Tile.Y).Distinct().Count()), Is.EqualTo(1), $"seed {seed}: in a line");
                Assert.That(bays.Count(bay => bay.Bay.Announces), Is.EqualTo(1), $"seed {seed}: the room speaks once, not once a pod");
                var exitBay = bays.Find(bay => bay.Tile == raidMap.ExtractionTiles[0]);
                Assert.That(exitBay.Uid, Is.Not.EqualTo(default(EntityUid)), $"seed {seed}: a pod on the exit's tile");
                Assert.That(raidMap.ExtractionPoints[0], Is.EqualTo(exitBay.Uid), $"seed {seed}: that pod is the exit's point");
                Assert.That(exitBay.Bay.Announces, Is.True, $"seed {seed}: and the room's voice");
                Assert.That(bays.Select(bay => SEntMan.System<KsRaidExitGroupSystem>().GetMain(bay.Uid)), Is.All.EqualTo(exitBay.Uid), $"seed {seed}: the pods are one exit, which goes by it");
                Assert.That(bays.TrueForAll(bay => SEntMan.HasComponent<KsExtractionPointComponent>(bay.Uid)), Is.True, $"seed {seed}: every pod extracts");

                Assert.That(room.Tiles.TrueForAll(raidMap.Distance.ContainsKey), Is.True, $"seed {seed}: every tile walkable from the insertions");
                var minDistance = SProtoMan.Index(_theme).MinExtractionDistance;
                foreach (var tile in raidMap.ExtractionTiles)
                {
                    Assert.That(raidMap.Distance[tile], Is.GreaterThanOrEqualTo(minDistance), $"seed {seed}: exit {tile} far enough from the insertions");
                }
            });
            await Server.WaitPost(() => SEntMan.DeleteEntity(mapUid));
        }
    }

    /// <summary>
    ///     The room has exactly one way in, in the middle of a long side of its floor. The raid turns its whole
    ///         preset, so the room's south is not the map's: the room's own frame is what the layout keeps.
    /// </summary>
    [Test]
    public async Task PodRoomHasOneDoorInTheMiddleOfALongSide()
    {
        foreach (var seed in Seeds)
        {
            var mapUid = await Generate(_theme, seed);
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                var room = GetPodRoom(raidMap, seed);
                var roomTiles = new HashSet<Vector2i>(room.Tiles);
                var doors = new HashSet<Vector2i>();
                foreach (var tile in room.Tiles)
                {
                    foreach (var offset in new[] { new Vector2i(0, 1), new Vector2i(0, -1), new Vector2i(1, 0), new Vector2i(-1, 0) })
                    {
                        if (raidMap.DoorTiles.Contains(tile + offset) && !roomTiles.Contains(tile + offset))
                            doors.Add(tile + offset);
                    }
                }

                Assert.That(doors, Has.Count.EqualTo(1), $"seed {seed}: one door");
                var door = doors.First();
                var (minimum, maximum) = (new Vector2i(room.Tiles.Min(tile => tile.X), room.Tiles.Min(tile => tile.Y)), new Vector2i(room.Tiles.Max(tile => tile.X), room.Tiles.Max(tile => tile.Y)));
                var wide = maximum.X - minimum.X + 1;
                var tall = maximum.Y - minimum.Y + 1;
                Assert.That(Math.Max(wide, tall) - Math.Min(wide, tall), Is.EqualTo(2), $"seed {seed}: the floor is 5 by 3, either way round");

                // The door is outside the floor on a long side (the side of length 5), in line with its middle.
                var onLongSide = wide > tall
                    ? door.X == (minimum.X + maximum.X) / 2 && (door.Y == minimum.Y - 1 || door.Y == maximum.Y + 1)
                    : door.Y == (minimum.Y + maximum.Y) / 2 && (door.X == minimum.X - 1 || door.X == maximum.X + 1);
                Assert.That(onLongSide, Is.True, $"seed {seed}: the door {door} is in the middle of a long side of {minimum}..{maximum}");
            });
            await Server.WaitPost(() => SEntMan.DeleteEntity(mapUid));
        }
    }

    /// <summary>
    ///     Two exits that are rooms get two rooms, each its own three pods and its own exit tile.
    /// </summary>
    [Test]
    public async Task TwoPodExitsGetTwoRooms()
    {
        foreach (var seed in Seeds)
        {
            var mapUid = await Generate(_twiceTheme, seed);
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                var podRooms = GetPodRooms(raidMap);
                Assert.That(podRooms, Has.Count.EqualTo(2), $"seed {seed}: a room for each");
                Assert.That(raidMap.RoomExitCount, Is.EqualTo(2), $"seed {seed}: two exits that are rooms");
                Assert.That(podRooms.Select(room => GetBays(raidMap, room).Count), Is.All.EqualTo(3), $"seed {seed}: three pods in each");
                for (var index = 0; index < 2; index++)
                {
                    Assert.That(podRooms.Count(room => room.Tiles.Contains(raidMap.ExtractionTiles[index])), Is.EqualTo(1), $"seed {seed}: exit {index} in one room");
                }
            });
            await Server.WaitPost(() => SEntMan.DeleteEntity(mapUid));
        }
    }

    /// <summary>
    ///     A pod room nearer to the insertions than an exit may be is no exit and fails nothing: its pods are spent
    ///         (empty bays, no live extraction point), and the exit goes to a plain tile, so the raid has as many exits
    ///         as the theme asks for.
    /// </summary>
    [Test]
    public async Task PodRoomTooNearTheInsertionsIsSpentAndTheExitGoesElsewhere()
    {
        var retiredSeeds = 0;
        for (var seed = 1; seed <= RetireSeeds; seed++)
        {
            var mapUid = await Generate(_farTheme, seed);
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                Assert.That(raidMap.ExtractionTiles, Has.Count.EqualTo(3), $"seed {seed}: the theme's extraction count, whatever the rooms");
                Assert.That(raidMap.ExtractionPoints, Has.Count.EqualTo(3), $"seed {seed}: a point on each");
                foreach (var roomIndex in raidMap.RetiredExitRooms)
                {
                    retiredSeeds++;
                    var bays = GetBays(raidMap, raidMap.Rooms[roomIndex]);
                    Assert.That(bays, Has.Count.EqualTo(3), $"seed {seed}: the retired room still holds its pods");
                    Assert.That(bays.TrueForAll(bay => bay.Bay.Spent), Is.True, $"seed {seed}: every pod of it is spent");
                    Assert.That(bays.TrueForAll(bay => !SComp<KsExtractionPointComponent>(bay.Uid).Live), Is.True, $"seed {seed}: and no live extraction point");
                    Assert.That(raidMap.ExtractionTiles.Exists(tile => raidMap.Rooms[roomIndex].Tiles.Contains(tile)), Is.False, $"seed {seed}: no exit stands in it");
                }
            });

            // The raid opening makes every point on its map live, but a spent pod stays out of it.
            await Server.WaitPost(() =>
            {
                // As the rule does: the map unpauses, then the raid is announced open.
                Server.System<SharedMapSystem>().SetPaused(mapUid, false);
                var started = new KsRaidStartedEvent(EntityUid.Invalid, mapUid, 0, 0, TimeSpan.Zero);
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref started);
            });
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                foreach (var roomIndex in raidMap.RetiredExitRooms)
                {
                    Assert.That(GetBays(raidMap, raidMap.Rooms[roomIndex]).TrueForAll(bay => !SComp<KsExtractionPointComponent>(bay.Uid).Live),
                        Is.True, $"seed {seed}: a spent pod stays dead when the raid opens");
                }
            });
            await Server.WaitPost(() => SEntMan.DeleteEntity(mapUid));
        }

        Assert.That(retiredSeeds, Is.GreaterThan(0), "the far theme retires a pod room on some seed, or this test proves nothing");
    }

    /// <summary>
    ///     The room's power shows in its own wall lights, which are bus loads and so follow the district.
    /// </summary>
    [Test]
    public async Task PodRoomHasItsOwnLightsOnTheBus()
    {
        var mapUid = await Generate(_theme, Seeds[0]);
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var room = GetPodRoom(raidMap, Seeds[0]);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var lights = 0;
            var query = SEntMan.AllEntityQueryEnumerator<KsPowerBusLoadComponent, Content.Shared.Light.Components.PoweredLightComponent, TransformComponent>();
            while (query.MoveNext(out _, out _, out _, out var transformComponent))
            {
                if (transformComponent.ParentUid == raidMap.GridUid
                    && room.Tiles.Contains(mapSystem.TileIndicesFor(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), transformComponent.Coordinates)))
                    lights++;
            }

            Assert.That(lights, Is.EqualTo(2), "two bus-fed wall lights in the room");
        });
    }
}
