#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Golden;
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

    private const string ThemeHead = @"
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  minExtractionDistance: 30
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

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeExitRoom
  extractionCount: 2" + OneExitRoom + ThemeHead + @"

- type: ksRaidTheme
  id: KsTestRaidThemeExitRoomTwice
  extractionCount: 3" + TwoExitRooms + ThemeHead + @"
";

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeExitRoom";
    private readonly ProtoId<KsRaidThemePrototype> _twiceTheme = "KsTestRaidThemeExitRoomTwice";
    private readonly ProtoId<DungeonRoomPrototype> _podRoom = "KsRaidEscapePodRoom";
    private readonly EntProtoId _extractionPoint = "KsTestGoldenBeacon";

    private async Task<EntityUid> Generate(ProtoId<KsRaidThemePrototype> themeId, int seed)
    {
        if (!SProtoMan.HasIndex(_podRoom))
            Assert.Ignore($"{_podRoom} is module data and the module is not here.");

        var job = await KsRaidGoldenGeneration.RunJob(Pair, SProtoMan.Index(themeId), _extractionPoint, seed);
        Assert.That(job.Result, Is.Not.Null, $"seed {seed}: the raid was generated");
        return job.Result!.Value;
    }

    private List<KsRaidRoom> GetPodRooms(KsRaidMapComponent raidMap)
    {
        return raidMap.Rooms.FindAll(room => room.Template == _podRoom);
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
            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            if (transformComponent.ParentUid == grid.Owner && room.Tiles.Contains(tile))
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
                var podRooms = GetPodRooms(raidMap);
                Assert.That(podRooms, Has.Count.EqualTo(1), $"seed {seed}: one room for the one exit that is a room");
                var room = podRooms[0];
                Assert.That(room.Tiles, Has.Count.EqualTo(15), $"seed {seed}: 5 by 3 inside its walls");
                Assert.That(raidMap.RoomExitCount, Is.EqualTo(1), $"seed {seed}: the room is one exit");
                Assert.That(raidMap.ExtractionTiles, Has.Count.EqualTo(2), $"seed {seed}: the theme's extraction count, the room counted once");
                Assert.That(room.Tiles, Does.Contain(raidMap.ExtractionTiles[0]), $"seed {seed}: the exit stands in the room");

                var bays = GetBays(raidMap, room);
                Assert.That(bays, Has.Count.EqualTo(3), $"seed {seed}: three pods in the room");
                Assert.That(bays.Select(bay => bay.Tile.Y).Distinct().Count(), Is.EqualTo(1), $"seed {seed}: in a row");
                Assert.That(bays.Count(bay => bay.Bay.Announces), Is.EqualTo(1), $"seed {seed}: the room speaks once, not once a pod");
                var exitBay = bays.Find(bay => bay.Tile == raidMap.ExtractionTiles[0]);
                Assert.That(exitBay.Uid, Is.Not.EqualTo(default(EntityUid)), $"seed {seed}: a pod on the exit's tile");
                Assert.That(raidMap.ExtractionPoints[0], Is.EqualTo(exitBay.Uid), $"seed {seed}: that pod is the exit's point");
                Assert.That(exitBay.Bay.Announces, Is.True, $"seed {seed}: and the room's voice");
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
    ///     The room has exactly one way in, on its south side, in the middle.
    /// </summary>
    [Test]
    public async Task PodRoomHasOneDoorOnTheSouth()
    {
        foreach (var seed in Seeds)
        {
            var mapUid = await Generate(_theme, seed);
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                var room = GetPodRooms(raidMap)[0];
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
                var southRow = room.Tiles.Min(tile => tile.Y);
                var middleColumn = (room.Tiles.Min(tile => tile.X) + room.Tiles.Max(tile => tile.X)) / 2;
                Assert.That(door, Is.EqualTo(new Vector2i(middleColumn, southRow - 1)), $"seed {seed}: on the south side, in the middle");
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
    ///     The room's power shows in its own wall lights, which are bus loads and so follow the district.
    /// </summary>
    [Test]
    public async Task PodRoomHasItsOwnLightsOnTheBus()
    {
        var mapUid = await Generate(_theme, Seeds[0]);
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var room = GetPodRooms(raidMap)[0];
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
