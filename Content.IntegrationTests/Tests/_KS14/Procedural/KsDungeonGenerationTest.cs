#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using Content.Shared.Procedural.DungeonGenerators;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     Runs real dungeon generation jobs for the configs the extraction mode relies on, over several seeds: each must
///         produce rooms without logging an error, leave no job behind, and give the same dungeon for the same seed.
///         Covers upstream's configs, the mode's sealed copies of them, and the module's own config when the module is
///         there, then the fork's room-link and corridor-network layers on test configs of their own. Each run's length
///         in ticks, and for the mode's configs what connects to what, is written to the test output.
/// </summary>
[TestFixture]
[TestOf(typeof(DungeonSystem))]
public sealed class KsDungeonGenerationTest : GameTest
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    private readonly ProtoId<DungeonConfigPrototype> _experiment = "Experiment";

    private readonly ProtoId<DungeonConfigPrototype> _postLayerFirst = "KsTestDungeonPostLayerFirst";

    private readonly ProtoId<DungeonConfigPrototype> _linked = "KsTestDungeonLinked";

    private readonly ProtoId<DungeonConfigPrototype> _network = "KsTestDungeonNetwork";

    // The module's atlas config; private data, so only tested where the module is checked out (and not static, so the
    // YAML linter does not demand it of public checkouts).
    private readonly ProtoId<DungeonConfigPrototype> _moduleConfig = "KsSsx04";

    // KsTestDungeonPostLayerFirst: a layer that works on "the last dungeon", run before any layer has made one.
    // KsTestDungeonLinked: rooms one, two, and three to five tiles apart (inside the test packs and across pack
    // slots), every candidate linked. KsTestDungeonNetwork: upstream's packs, no links, every side gets a door it can
    // and every loop budget is spent.
    [TestPrototypes]
    private const string Prototypes = @"
- type: dungeonConfig
  id: KsTestDungeonPostLayerFirst
  layers:
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel

# Upstream's BaseAirlock and BaseWindow pick one of their entries (a door or just a cable; a grille or a window), so
# the test configs use tables that always spawn the door and the window.
- type: entityTable
  id: KsTestDungeonDoor
  table: !type:AllSelector
    children:
    - id: AirlockGlass

- type: entityTable
  id: KsTestDungeonWindow
  table: !type:AllSelector
    children:
    - id: Grille
    - id: Window

- type: dungeonRoomPack
  id: KsTestDungeonPackTight
  ksOptIn: true
  size: 17,17
  rooms:
  - 0,0,5,17
  - 6,0,11,11
  - 13,0,16,13
  - 6,12,11,17

- type: dungeonRoomPack
  id: KsTestDungeonPackWide
  ksOptIn: true
  size: 17,17
  rooms:
  - 0,0,5,17
  - 9,0,16,7
  - 9,10,16,17

- type: dungeonConfig
  id: KsTestDungeonLinked
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - Bucket
    ksPacks:
    - KsTestDungeonPackTight
    - KsTestDungeonPackWide
  - !type:KsRoomLinkDunGen
    tile: FloorSteel
    maxGap: 5
    linkChance: 1
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:EntranceFlankDunGen
    tile: FloorSteel
    contents: KsTestDungeonWindow
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel

- type: dungeonConfig
  id: KsTestDungeonNetwork
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - Bucket
    - Wow
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    extraEntranceChance: 1
    maxEntrancesPerRoom: 4
    loopFraction: 1
    loopMinDetour: 1.5
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:EntranceFlankDunGen
    tile: FloorSteel
    contents: KsTestDungeonWindow
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
";

    private static readonly int[] Seeds = [1, 7, 31337];

    // What stock Experiment generated for each of Seeds before the fork's dungeon layers, pack filter and flank fix
    // existed (captured from the unmodified code): Fingerprint() over tiles, entities, rooms, entrances and corridors.
    // If you changed dungeon generation or upstream's dungeon data on purpose, recapture from the test output.
    private static readonly Dictionary<int, string> StockExperimentFingerprints = new()
    {
        [1] = "C06F0C3080208956",
        [7] = "F925667544B47E26",
        [31337] = "3ED14A63413839B6",
    };

    private static readonly Vector2i[] Sides = [Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right];

    public override PoolSettings PoolSettings => new() { Dirty = true };

    // Upstream's configs the mode's are made from, and the mode's sealed copies of them. Static, so the YAML linter checks
    // every one exists.
    private static readonly ProtoId<DungeonConfigPrototype>[] StockConfigs = ["Experiment", "LavaBrig", "SnowyLabs", "Haunted", "Mineshaft"];

    private static readonly ProtoId<DungeonConfigPrototype>[] SealedConfigs = ["KsRaidSealedExperiment", "KsRaidSealedLavaBrig", "KsRaidSealedSnowyLabs"];

    private static IEnumerable<TestCaseData> Configs()
    {
        foreach (var config in StockConfigs)
        {
            yield return new TestCaseData(config, false);
        }

        foreach (var config in SealedConfigs)
        {
            yield return new TestCaseData(config, true);
        }
    }

    [Test]
    [TestCaseSource(nameof(Configs))]
    public async Task ConfigGeneratesRoomsOverSeeds(ProtoId<DungeonConfigPrototype> configId, bool isSealed)
    {
        await GeneratesRoomsOverSeeds(SProtoMan.Index(configId), isSealed);
    }

    [Test]
    public async Task ModuleConfigGeneratesRoomsOverSeeds()
    {
        if (!SProtoMan.TryIndex(_moduleConfig, out var config))
        {
            Assert.Ignore($"{_moduleConfig} is module data and the module is not here.");
            return;
        }

        await GeneratesRoomsOverSeeds(config, isSealed: true);
    }

    /// <param name="isSealed">
    ///     The config is meant to have no way out: no floor that can be walked on borders the void.
    /// </param>
    private async Task GeneratesRoomsOverSeeds(DungeonConfigPrototype config, bool isSealed)
    {
        var configId = config.ID;

        foreach (var seed in Seeds)
        {
            var summary = string.Empty;
            var first = await Generate(config, seed, isSealed, (_, dungeons) => summary = Summarise(dungeons));
            TestContext.Out.WriteLine($"KsDungeonGenerationTest: {configId} seed {seed}: {summary}, {first.Ticks} ticks, fingerprint {first.Fingerprint}");

            Assert.That(first.Rooms, Is.Not.Empty, $"{configId} seed {seed}: no rooms were generated");

            // Same seed, fresh grid: the same dungeon, tile for tile.
            var second = await Generate(config, seed);
            Assert.That(second.Fingerprint, Is.EqualTo(first.Fingerprint), $"{configId} seed {seed}: generating again gave a different dungeon");

            Assert.That(Server.System<DungeonSystem>().KsActiveJobCount, Is.EqualTo(0),
                $"{configId} seed {seed}: finished jobs were left registered");
        }
    }

    [Test]
    public async Task SeedsGiveDifferentRooms()
    {
        var config = SProtoMan.Index(_experiment);
        var a = await Generate(config, Seeds[0]);
        var b = await Generate(config, Seeds[1]);

        Assert.That(b.Rooms, Is.Not.EqualTo(a.Rooms), "different seeds produced identical rooms, so the same-seed check proves nothing");
        Assert.That(b.Fingerprint, Is.Not.EqualTo(a.Fingerprint), "different seeds produced identical fingerprints, so the same-seed check proves nothing");
    }

    [Test]
    public async Task LayerNeedingAPreviousDungeonIsSkippedWhenThereIsNone()
    {
        var config = SProtoMan.Index(_postLayerFirst);

        // Generate throws the job's exception, so an index error from dungeons[^1] fails here.
        var result = await Generate(config, Seeds[0]);

        Assert.That(result.Rooms, Is.Empty);
    }

    [Test]
    public async Task EmptyDungeonsAreNotShared()
    {
        await Server.WaitAssertion(() =>
        {
            var a = Dungeon.Empty;
            var b = Dungeon.Empty;

            Assert.That(a, Is.Not.SameAs(b));

            a.AddRoom(new DungeonRoom(
                new HashSet<Vector2i> { Vector2i.Zero },
                Vector2.Zero,
                new Box2i(Vector2i.Zero, Vector2i.One),
                new HashSet<Vector2i>()));

            Assert.That(Dungeon.Empty.Rooms, Is.Empty, "a room added to one Dungeon.Empty showed up in the next");
        });
    }

    /// <summary>
    ///     A stock config generates exactly what it did before the fork's layers, pack filter and flank fix existed,
    ///         and none of them leave a trace on it.
    /// </summary>
    [Test]
    public async Task StockConfigsAreUntouched()
    {
        var config = SProtoMan.Index(_experiment);

        foreach (var seed in Seeds)
        {
            var result = await Generate(config, seed, inspect: (_, dungeons) =>
            {
                foreach (var dungeon in dungeons)
                {
                    Assert.That(dungeon.KsConnections, Is.Empty, $"seed {seed}: a stock config recorded fork connections");
                    Assert.That(dungeon.KsDoorTiles, Is.Empty, $"seed {seed}: a stock config has fork-made doors");

                    foreach (var pack in dungeon.KsPacks)
                    {
                        Assert.That(SProtoMan.Index(pack).KsOptIn, Is.False, $"seed {seed}: a stock config used the opt-in pack {pack}");
                    }

                    foreach (var room in dungeon.Rooms)
                    {
                        Assert.That(room.Entrances, Has.Count.AtMost(1), $"seed {seed}: a stock room at {room.Bounds} has several entrances");
                    }
                }
            });

            Assert.That(result.Fingerprint, Is.EqualTo(StockExperimentFingerprints[seed]),
                $"{_experiment} seed {seed} no longer generates what it did before the fork's dungeon layers");
        }
    }

    /// <summary>
    ///     PrefabDunGen with a pack list uses only the packs listed, opt-in ones included.
    /// </summary>
    [Test]
    public async Task PackListIsHonoured()
    {
        var config = SProtoMan.Index(_linked);
        var listed = config.Layers.OfType<PrefabDunGen>().Single().KsPacks!;

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, inspect: (_, dungeons) =>
            {
                var packs = dungeons.SelectMany(dungeon => dungeon.KsPacks).ToList();
                Assert.That(packs, Is.Not.Empty, $"seed {seed}: no packs were recorded");
                Assert.That(packs.Distinct(), Is.SubsetOf(listed), $"seed {seed}: a pack outside the config's list was used");
            });
        }
    }

    /// <summary>
    ///     Facing rooms are joined straight through the wall: one door in a shared wall, a door in each wall two apart,
    ///         and a walled passage with a door at each end further apart.
    /// </summary>
    [Test]
    public async Task LinksJoinFacingRoomsDirectly()
    {
        var config = SProtoMan.Index(_linked);
        var gapsSeen = new HashSet<int>();

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, isSealed: true, inspect: (mapUid, dungeons) =>
            {
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);

                foreach (var dungeon in dungeons)
                {
                    foreach (var link in dungeon.KsConnections.Where(connection => connection.Kind == KsDungeonConnectionKind.Link))
                    {
                        var roomA = dungeon.Rooms[link.RoomA];
                        var roomB = dungeon.Rooms[link.RoomB];
                        var step = Inward(roomA, link.DoorA) * -1;
                        var gap = (link.DoorB - link.DoorA).X * step.X + (link.DoorB - link.DoorA).Y * step.Y + 1;
                        var where = $"seed {seed}: link {link.DoorA} -> {link.DoorB}";
                        gapsSeen.Add(gap);

                        Assert.That(link.DoorA + step * (gap - 1), Is.EqualTo(link.DoorB), $"{where} is not a straight run");
                        Assert.That(roomB.Tiles, Does.Contain(link.DoorB + step), $"{where} does not lead into the room it joins");
                        Assert.That(HasDoor(mapUid, grid, link.DoorA) && HasDoor(mapUid, grid, link.DoorB), Is.True,
                            $"{where} has no door at an end: {Describe(mapUid, link.DoorA)} {Describe(mapUid, link.DoorB)}");

                        var perpendicular = new Vector2i(step.Y, step.X);

                        for (var k = 1; k < gap - 1; k++)
                        {
                            var tile = link.DoorA + step * k;
                            Assert.That(CanStand(mapUid, grid, tile), Is.True, $"{where}: passage tile {tile} cannot be walked on: {Describe(mapUid, tile)}");
                            Assert.That(CanStand(mapUid, grid, tile + perpendicular) || CanStand(mapUid, grid, tile - perpendicular), Is.False,
                                $"{where}: passage tile {tile} is open at the side: {Describe(mapUid, tile)}");
                        }
                    }
                }
            });
        }

        Assert.That(gapsSeen, Does.Contain(1), "no shared-wall link was made, so that case is untested");
        Assert.That(gapsSeen, Does.Contain(2), "no link across a two-tile gap was made, so that case is untested");
        Assert.That(gapsSeen.Any(gap => gap >= 3), Is.True, "no link with a passage was made, so that case is untested");
    }

    /// <summary>
    ///     Every entrance holds a door and nothing else that stops a mob, and no two doors touch unless they are the
    ///         two ends of one link.
    /// </summary>
    [Test]
    public async Task NoDoorIsBlocked()
    {
        foreach (var configId in new[] { _linked, _network })
        {
            var config = SProtoMan.Index(configId);

            foreach (var seed in Seeds)
            {
                await Generate(config, seed, inspect: (mapUid, dungeons) =>
                {
                    var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);

                    foreach (var dungeon in dungeons)
                    {
                        var pairs = dungeon.KsConnections
                            .Where(connection => connection.Kind == KsDungeonConnectionKind.Link)
                            .Select(connection => (connection.DoorA, connection.DoorB))
                            .ToHashSet();
                        var entrances = dungeon.Rooms.SelectMany(room => room.Entrances).ToList();

                        foreach (var entrance in entrances)
                        {
                            Assert.That(HasDoor(mapUid, grid, entrance) && CanStand(mapUid, grid, entrance), Is.True,
                                $"{configId} seed {seed}: entrance {entrance} is not a clear door: {Describe(mapUid, entrance)}");

                            foreach (var other in entrances)
                            {
                                if (other == entrance || pairs.Contains((entrance, other)) || pairs.Contains((other, entrance)))
                                    continue;

                                Assert.That(Math.Max(Math.Abs(other.X - entrance.X), Math.Abs(other.Y - entrance.Y)), Is.GreaterThan(1),
                                    $"{configId} seed {seed}: entrances {entrance} and {other} touch");
                            }
                        }
                    }
                });
            }
        }
    }

    /// <summary>
    ///     Rooms get more than one entrance, and every entrance opens onto floor.
    /// </summary>
    [Test]
    public async Task RoomsGetSeveralEntrances()
    {
        var config = SProtoMan.Index(_network);

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, isSealed: true, inspect: (mapUid, dungeons) =>
            {
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                var rooms = dungeons.SelectMany(dungeon => dungeon.Rooms).ToList();

                Assert.That(rooms.Max(room => room.Entrances.Count), Is.AtLeast(2), $"seed {seed}: no room has more than one entrance");

                foreach (var room in rooms)
                {
                    foreach (var entrance in room.Entrances)
                    {
                        var outside = entrance - Inward(room, entrance);
                        Assert.That(IsFloor(mapUid, grid, outside), Is.True,
                            $"seed {seed}: entrance {entrance} of the room at {room.Bounds} opens onto nothing: {Describe(mapUid, entrance)}");
                    }
                }
            });
        }
    }

    /// <summary>
    ///     A walk over passable tiles from the first room reaches every room.
    /// </summary>
    [Test]
    public async Task EveryRoomIsReachable()
    {
        foreach (var configId in new[] { _linked, _network })
        {
            var config = SProtoMan.Index(configId);

            foreach (var seed in Seeds)
            {
                await Generate(config, seed, inspect: (mapUid, dungeons) =>
                {
                    var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                    var rooms = dungeons.SelectMany(dungeon => dungeon.Rooms).ToList();
                    var reached = Walk(mapUid, grid, rooms[0].Tiles.Where(tile => CanStand(mapUid, grid, tile)));

                    foreach (var room in rooms)
                    {
                        Assert.That(room.Tiles.Any(reached.Contains), Is.True,
                            $"{configId} seed {seed}: the room at {room.Bounds} cannot be walked to from the room at {rooms[0].Bounds}");
                    }
                });
            }
        }
    }

    /// <summary>
    ///     Loops are built: as a graph over rooms the connections have more edges than a tree.
    /// </summary>
    [Test]
    public async Task LoopsMakeCycles()
    {
        var config = SProtoMan.Index(_network);

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, inspect: (_, dungeons) =>
            {
                foreach (var dungeon in dungeons)
                {
                    var loops = dungeon.KsConnections.Count(connection => connection.Kind == KsDungeonConnectionKind.Loop);
                    var roomPairs = dungeon.KsConnections
                        .Select(connection => (Math.Min(connection.RoomA, connection.RoomB), Math.Max(connection.RoomA, connection.RoomB)))
                        .ToHashSet();

                    Assert.That(loops, Is.AtLeast(1), $"seed {seed}: no loop was built");
                    Assert.That(roomPairs, Has.Count.GreaterThan(dungeon.Rooms.Count - 1), $"seed {seed}: the rooms are joined as a tree, with no cycle");
                }
            });
        }
    }

    /// <summary>
    ///     Rooms, links, corridors and loops in a generated dungeon, and how many rooms connect to more than one thing.
    /// </summary>
    private static string Summarise(List<Dungeon> dungeons)
    {
        var connections = dungeons.SelectMany(dungeon => dungeon.KsConnections).ToList();
        var rooms = dungeons.Sum(dungeon => dungeon.Rooms.Count);
        var perRoom = new Dictionary<(int, int), int>();

        for (var d = 0; d < dungeons.Count; d++)
        {
            foreach (var connection in dungeons[d].KsConnections)
            {
                perRoom[(d, connection.RoomA)] = perRoom.GetValueOrDefault((d, connection.RoomA)) + 1;
                perRoom[(d, connection.RoomB)] = perRoom.GetValueOrDefault((d, connection.RoomB)) + 1;
            }
        }

        int Count(KsDungeonConnectionKind kind) => connections.Count(connection => connection.Kind == kind);

        return $"{rooms} rooms, {Count(KsDungeonConnectionKind.Link)} links, {Count(KsDungeonConnectionKind.Corridor)} corridors, " +
               $"{Count(KsDungeonConnectionKind.Spur)} spurs, {Count(KsDungeonConnectionKind.Loop)} loops, " +
               $"{perRoom.Values.Count(count => count > 1)} rooms with more than one connection";
    }

    /// <summary>
    ///     The step from an entrance into the room it belongs to.
    /// </summary>
    private static Vector2i Inward(DungeonRoom room, Vector2i entrance)
    {
        foreach (var side in Sides)
        {
            if (room.Tiles.Contains(entrance + side))
                return side;
        }

        Assert.Fail($"entrance {entrance} does not touch the room at {room.Bounds}");
        return Vector2i.Zero;
    }

    /// <summary>
    ///     What one generation run left behind: every room's bounds in order, a fingerprint of everything generated
    ///         (tiles, entities, rooms, entrances, corridors, fork connections) and how many ticks it took.
    /// </summary>
    private sealed record GenerationResult(List<Box2i> Rooms, string Fingerprint, int Ticks);

    /// <summary>
    ///     Generates one dungeon on a new map and returns what it made. Fails the test if the server logged an error
    ///         meanwhile. <paramref name="inspect"/> runs on the game thread before the map is deleted.
    /// </summary>
    private async Task<GenerationResult> Generate(
        DungeonConfigPrototype config,
        int seed,
        bool isSealed = false,
        Action<EntityUid, List<Dungeon>>? inspect = null)
    {
        var dungeonSystem = Server.System<DungeonSystem>();
        var mapSystem = Server.System<MapSystem>();

        EntityUid mapUid = default;
        Task<List<Dungeon>>? task = null;

        await Server.WaitPost(() =>
        {
            mapUid = mapSystem.CreateMap(out _, runMapInit: false);
            var grid = Server.EntMan.EnsureComponent<MapGridComponent>(mapUid);
            task = dungeonSystem.GenerateDungeonAsync(config, mapUid, grid, Vector2i.Zero, seed);
        });

        var ticks = 0;
        for (; ticks < MaxTicksPerDungeon && !task!.IsCompleted; ticks++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(task!.IsCompleted, Is.True, $"{config.ID} seed {seed}: generation did not finish in {MaxTicksPerDungeon} ticks");
        TestContext.Out.WriteLine($"KsDungeonGenerationTest: {config.ID} seed {seed} took {ticks} ticks");
        var dungeons = await task;

        // Let the system's own cleanup run too.
        await Pair.RunTicksSync(2);

        Assert.That(Pair.ServerLogHandler.FailingLogs, Is.Empty, $"{config.ID} seed {seed}: error logged during generation");

        var rooms = dungeons.SelectMany(d => d.Rooms).Select(r => r.Bounds).ToList();
        var fingerprint = string.Empty;

        await Server.WaitAssertion(() =>
        {
            fingerprint = Fingerprint(mapUid, dungeons);

            if (isSealed)
            {
                var openings = FindWaysOut(mapUid, dungeons.SelectMany(dungeon => dungeon.RoomTiles));
                Assert.That(openings, Is.Empty, $"{config.ID} seed {seed}: walkable tiles border the void at {string.Join(", ", openings.Take(10).Select(tile => Describe(mapUid, tile)))}");
            }

            inspect?.Invoke(mapUid, dungeons);
        });

        await Server.WaitPost(() => Server.EntMan.DeleteEntity(mapUid));
        return new GenerationResult(rooms, fingerprint, ticks);
    }

    /// <summary>
    ///     A hash of everything a generation run made: every tile and its kind, every entity on the grid by prototype
    ///         and position, every room's bounds and entrances in order, the corridor tiles, and the fork layers'
    ///         connections. Two runs with the same hash generated the same dungeon.
    /// </summary>
    private string Fingerprint(EntityUid mapUid, List<Dungeon> dungeons)
    {
        var mapSystem = Server.System<MapSystem>();
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
        var lines = new List<string>();

        var tiles = mapSystem.GetAllTilesEnumerator(mapUid, grid);
        while (tiles.MoveNext(out var tileRef))
        {
            lines.Add($"t {tileRef.Value.GridIndices} {tileDefinitionManager[tileRef.Value.Tile.TypeId].ID}");
        }

        var children = SEntMan.GetComponent<TransformComponent>(mapUid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            var position = SEntMan.GetComponent<TransformComponent>(childUid).LocalPosition;
            var prototype = SEntMan.GetComponent<MetaDataComponent>(childUid).EntityPrototype?.ID ?? "?";
            lines.Add(FormattableString.Invariant($"e {prototype} {position.X:0.00},{position.Y:0.00}"));
        }

        lines.Sort(StringComparer.Ordinal);

        foreach (var dungeon in dungeons)
        {
            lines.Add("dungeon");

            foreach (var room in dungeon.Rooms)
            {
                lines.Add($"room {room.Bounds} {string.Join(";", room.Entrances)}");
            }

            lines.Add("corridors " + string.Join(";", dungeon.CorridorTiles.OrderBy(tile => tile.X).ThenBy(tile => tile.Y)));
            KsFingerprintConnections(dungeon, lines);
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return Convert.ToHexString(bytes)[..16];
    }

    // Fork layers' connections; nothing for stock configs, so their fingerprints are what they were before.
    private static void KsFingerprintConnections(Dungeon dungeon, List<string> lines)
    {
        foreach (var connection in dungeon.KsConnections)
        {
            lines.Add($"connection {connection}");
        }
    }

    /// <summary>
    ///     Floor that can be walked to from a room (nothing anchored on the way that stops a walking mob, doors and
    ///         climbables aside) with a side open to the void. Stray floor outside the walls that nothing leads to is not a way out.
    /// </summary>
    private List<Vector2i> FindWaysOut(EntityUid mapUid, IEnumerable<Vector2i> roomTiles)
    {
        var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
        var openings = new List<Vector2i>();

        foreach (var tile in Walk(mapUid, grid, roomTiles.Where(tile => CanStand(mapUid, grid, tile))))
        {
            foreach (var offset in Sides)
            {
                if (!IsFloor(mapUid, grid, tile + offset))
                {
                    openings.Add(tile);
                    break;
                }
            }
        }

        return openings;
    }

    /// <summary>
    ///     Every tile a walking mob reaches from <paramref name="startTiles"/>.
    /// </summary>
    private HashSet<Vector2i> Walk(EntityUid mapUid, MapGridComponent grid, IEnumerable<Vector2i> startTiles)
    {
        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();

        foreach (var tile in startTiles)
        {
            if (reached.Add(tile))
                queue.Enqueue(tile);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Sides)
            {
                var next = tile + offset;

                if (!reached.Contains(next) && CanStand(mapUid, grid, next))
                {
                    reached.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        return reached;
    }

    private bool IsFloor(EntityUid mapUid, MapGridComponent grid, Vector2i tile)
    {
        return Server.System<MapSystem>().TryGetTileRef(mapUid, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
    }

    /// <summary>
    ///     Floor with nothing anchored on it that stops a walking mob, doors and climbables aside.
    /// </summary>
    private bool CanStand(EntityUid mapUid, MapGridComponent grid, Vector2i tile)
    {
        if (!IsFloor(mapUid, grid, tile))
            return false;

        var anchored = Server.System<MapSystem>().GetAnchoredEntities(mapUid, grid, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (SEntMan.TryGetComponent<PhysicsComponent>(anchoredUid, out var physicsComponent)
                && physicsComponent.CanCollide
                && physicsComponent.Hard
                && (physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0
                && !SEntMan.HasComponent<DoorComponent>(anchoredUid)
                && !SEntMan.HasComponent<ClimbableComponent>(anchoredUid))
            {
                return false;
            }
        }

        return true;
    }

    private bool HasDoor(EntityUid mapUid, MapGridComponent grid, Vector2i tile)
    {
        var anchored = Server.System<MapSystem>().GetAnchoredEntities(mapUid, grid, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (SEntMan.HasComponent<DoorComponent>(anchoredUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     A tile and its eight neighbours, with what is anchored on each, for a failure message.
    /// </summary>
    private string Describe(EntityUid mapUid, Vector2i centre)
    {
        var mapSystem = Server.System<MapSystem>();
        var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
        var parts = new List<string>();

        for (var y = 1; y >= -1; y--)
        {
            for (var x = -1; x <= 1; x++)
            {
                var tile = centre + new Vector2i(x, y);
                var empty = !mapSystem.TryGetTileRef(mapUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty;
                var anchored = new List<string>();
                var enumerator = mapSystem.GetAnchoredEntities(mapUid, grid, tile);
                while (enumerator.MoveNext(out var anchoredUid))
                {
                    anchored.Add(SEntMan.GetComponent<MetaDataComponent>(anchoredUid.Value).EntityPrototype?.ID ?? "?");
                }

                parts.Add($"{tile}:{(empty ? "void" : "floor")}[{string.Join("+", anchored)}]");
            }
        }

        return "{" + string.Join(" ", parts) + "}";
    }
}
