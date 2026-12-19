#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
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
public sealed partial class KsDungeonGenerationTest : GameTest
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    private readonly ProtoId<DungeonConfigPrototype> _experiment = "Experiment";

    private readonly ProtoId<DungeonConfigPrototype> _postLayerFirst = "KsTestDungeonPostLayerFirst";

    private readonly ProtoId<DungeonConfigPrototype> _linked = "KsTestDungeonLinked";

    private readonly ProtoId<DungeonConfigPrototype> _network = "KsTestDungeonNetwork";

    private readonly ProtoId<DungeonConfigPrototype> _regionLook = "KsTestDungeonRegionLook";

    private readonly ProtoId<DungeonConfigPrototype> _cored = "KsTestDungeonCored";

    private readonly ProtoId<DungeonConfigPrototype> _coredThree = "KsTestDungeonCoredThree";

    // The raid config a connector was seen walled in (BoxedInConnectorIsJoined).
    private readonly ProtoId<DungeonConfigPrototype> _sealedExperiment = "KsRaidSealedExperiment";

    // What the cored test configs wall their outside with; the core's own wall comes from their dressing layer.
    private readonly EntProtoId _outerWall = "WallSolid";

    // The module's atlas config; private data, so only tested where the module is checked out (and not static, so the
    // YAML linter does not demand it of public checkouts).
    private readonly ProtoId<DungeonConfigPrototype> _moduleConfig = "KsSsx04";

    private readonly ProtoId<DungeonConfigPrototype> _sectored = "KsTestDungeonSectored";

    private readonly ProtoId<DungeonConfigPrototype> _sectoredRing20 = "KsTestDungeonSectoredRing20";

    private readonly ProtoId<DungeonPresetPrototype> _sectorPreset = "KsTestDungeonSectorPreset";

    // Fails KsDungeonSectors.Validate on purpose; only SectorPresetsAreSound reads it.
    private readonly ProtoId<DungeonPresetPrototype> _brokenSectorPreset = "KsTestDungeonSectorPresetBroken";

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

# KsTestDungeonNetwork with the outer corridors' look set by regionLooks alone, apart from the layer's tile and width.
- type: dungeonConfig
  id: KsTestDungeonRegionLook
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
    regionLooks:
      Outer:
        tile: FloorWhite
        width: 5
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

# A hole of side 24 in the middle of four upstream packs, eight tiles back from it.
- type: dungeonPreset
  id: KsTestDungeonCorePreset
  ksCoreHole: 25,25,49,49
  roomPacks:
  - 29,57,46,74
  - 29,0,46,17
  - 57,29,74,46
  - 0,29,17,46

# A 5x5 room in the middle and two in opposite corners; a connector slot on each side.
- type: ksDungeonCore
  id: KsTestDungeonCore
  halfExtent: 12
  rooms:
  - bounds: -2,-2,3,3
    role: Generator
  - bounds: -10,-10,-5,-5
  - bounds: 5,5,10,10
  connectors:
  - bounds: -1,7,2,12
    outward: North
  - bounds: -1,-12,2,-7
    outward: South
  - bounds: 7,-1,12,2
    outward: East
  - bounds: -12,-1,-7,2
    outward: West

# Every link, door and loop the layers can make, so the region rules are tried as hard as they can be.
- type: dungeonConfig
  id: KsTestDungeonCored
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonCorePreset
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
  - !type:KsRoomLinkDunGen
    tile: FloorSteel
    coreTile: FloorBlueCircuit
    maxGap: 5
    linkChance: 1
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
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
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel

- type: dungeonConfig
  id: KsTestDungeonCoredThree
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonCorePreset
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
    minConnectors: 3
    maxConnectors: 3
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
# A sectored preset, smaller than the raid's: a hole of side 24 at (48,48), a belt to 23 tiles beyond it, two 17x17
# slots a sector and a 17x7 slot on each side of the belt, belt gate slots near its corners (well round from the
# middle of each side, where the test core's connectors open) and two gate slots a bulkhead.
- type: dungeonPreset
  id: KsTestDungeonSectorPreset
  ksCoreHole: 48,48,72,72
  ksBelt: 25,25,95,95
  ksSectors: true
  roomPacks:
  - 20,0,37,17
  - 83,0,100,17
  - 0,20,17,37
  - 103,20,120,37
  - 0,83,17,100
  - 103,83,120,100
  - 20,103,37,120
  - 83,103,100,120
  - 52,33,69,40
  - 52,80,69,87
  - 33,52,40,69
  - 80,52,87,69
  ksGates:
  - bounds: 22,30,27,33
    wall: Belt
  - bounds: 93,30,98,33
    wall: Belt
  - bounds: 30,22,33,27
    wall: Belt
  - bounds: 30,93,33,98
    wall: Belt
  - bounds: 22,87,27,90
    wall: Belt
  - bounds: 93,87,98,90
    wall: Belt
  - bounds: 87,22,90,27
    wall: Belt
  - bounds: 87,93,90,98
    wall: Belt
  - bounds: 58,103,63,106
    wall: Bulkhead
  - bounds: 58,111,63,114
    wall: Bulkhead
  - bounds: 58,18,63,21
    wall: Bulkhead
  - bounds: 58,7,63,10
    wall: Bulkhead
  - bounds: 18,58,21,63
    wall: Bulkhead
  - bounds: 7,58,10,63
    wall: Bulkhead
  - bounds: 103,58,106,63
    wall: Bulkhead
  - bounds: 111,58,114,63
    wall: Bulkhead

# The same with one outer slot moved across the north axis, into both northern sectors, clear of every gate slot.
- type: dungeonPreset
  id: KsTestDungeonSectorPresetBroken
  ksCoreHole: 48,48,72,72
  ksBelt: 25,25,95,95
  ksSectors: true
  roomPacks:
  - 20,0,37,17
  - 83,0,100,17
  - 0,20,17,37
  - 103,20,120,37
  - 0,83,17,100
  - 103,83,120,100
  - 52,117,69,134
  - 83,103,100,120
  - 52,33,69,40
  - 52,80,69,87
  - 33,52,40,69
  - 80,52,87,69
  ksGates:
  - bounds: 22,30,27,33
    wall: Belt
  - bounds: 93,30,98,33
    wall: Belt
  - bounds: 30,22,33,27
    wall: Belt
  - bounds: 30,93,33,98
    wall: Belt
  - bounds: 22,87,27,90
    wall: Belt
  - bounds: 93,87,98,90
    wall: Belt
  - bounds: 87,22,90,27
    wall: Belt
  - bounds: 87,93,90,98
    wall: Belt
  - bounds: 58,103,63,106
    wall: Bulkhead
  - bounds: 58,111,63,114
    wall: Bulkhead
  - bounds: 58,18,63,21
    wall: Bulkhead
  - bounds: 58,7,63,10
    wall: Bulkhead
  - bounds: 18,58,21,63
    wall: Bulkhead
  - bounds: 7,58,10,63
    wall: Bulkhead
  - bounds: 103,58,106,63
    wall: Bulkhead
  - bounds: 111,58,114,63
    wall: Bulkhead

- type: dungeonRoomPack
  id: KsTestDungeonPackBelt
  ksOptIn: true
  size: 17,7
  rooms:
  - 0,0,7,7
  - 8,0,13,7
  - 14,0,17,7

- type: dungeonConfig
  id: KsTestDungeonSectored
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

# The raid's sectored preset, with the test core and rooms: its gate slots, turned and filled for real.
- type: dungeonConfig
  id: KsTestDungeonSectoredRing20
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsRaidSectorRing20
    ksPacks:
    - KsTestDungeonPackTight
    - KsTestDungeonPackWide
    - KsTestDungeonPackBelt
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
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
";

    private static readonly int[] Seeds = [1, 7, 31337];

    // More draws for the sector layer's counts and angles.
    private static readonly int[] SectorSeeds = [1, 7, 31337, 2, 3, 4];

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
    ///     Content: on every sealed raid config the corridor network is one place a mob can walk all of: every door
    ///         a corridor, spur or loop was built to can be walked to from every other, through rooms, links and
    ///         connectors. Some rooms are cut in two by their own walls (SnowyLabs' SnowyLab17x5c, SnowyLab7x5b and
    ///         others), and some atlas doors open onto a crystal or rock inside the room: neither joins what it seems
    ///         to. A link between two pockets no corridor reaches may be left cut off.
    /// </summary>
    [Test]
    public async Task CorridorsAreOneWalkableNetwork()
    {
        foreach (var configId in SealedConfigs)
        {
            var config = SProtoMan.Index(configId);

            foreach (var seed in SectorSeeds)
            {
                await Generate(config, seed, isSealed: true, inspect: (mapUid, dungeons) =>
                {
                    var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                    var corridorDoors = dungeons
                        .SelectMany(dungeon => dungeon.KsConnections)
                        .Where(connection => connection.Kind != KsDungeonConnectionKind.Link)
                        .SelectMany(connection => new[] { connection.DoorA, connection.DoorB })
                        .Distinct()
                        .OrderBy(tile => tile.X)
                        .ThenBy(tile => tile.Y)
                        .ToList();
                    Assert.That(corridorDoors, Is.Not.Empty, $"{configId} seed {seed}: no corridor");

                    var reached = Walk(mapUid, grid, corridorDoors.Take(1));
                    var cutOff = corridorDoors.Where(tile => !reached.Contains(tile)).ToList();
                    Assert.That(cutOff, Is.Empty,
                        $"{configId} seed {seed}: {cutOff.Count} corridor doors cannot be walked to from {corridorDoors[0]}, such as {string.Join(", ", cutOff.Take(3).Select(tile => Describe(mapUid, tile)))}");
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
    ///     The core can only be walked into through a connector room: a walk from the outer rooms with every connector
    ///         room and its doors shut reaches nothing inside the core's square; with them open it reaches a core room.
    /// </summary>
    [Test]
    public async Task CoreIsEnclosed()
    {
        var config = SProtoMan.Index(_cored);

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, isSealed: true, inspect: (mapUid, dungeons) =>
            {
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                var (dungeon, core) = SingleCore(dungeons, seed);
                var outerStarts = new List<Vector2i>();
                var connectorTiles = new HashSet<Vector2i>();

                foreach (var connector in core.Connectors)
                {
                    connectorTiles.UnionWith(dungeon.Rooms[connector.Room].Tiles);
                    connectorTiles.Add(connector.OuterDoor);
                    connectorTiles.Add(connector.InnerDoor);
                }

                for (var roomIndex = 0; roomIndex < dungeon.Rooms.Count; roomIndex++)
                {
                    if (dungeon.KsRegionOf(roomIndex) == KsDungeonRegion.Outer)
                        outerStarts.AddRange(dungeon.Rooms[roomIndex].Tiles.Where(tile => CanStand(mapUid, grid, tile)));
                }

                var shut = Walk(mapUid, grid, outerStarts, blocked: connectorTiles);
                var inside = shut.Where(core.Contains).ToList();
                Assert.That(inside, Is.Empty,
                    $"seed {seed}: the core is reached around its connectors at {string.Join(", ", inside.Take(5).Select(tile => Describe(mapUid, tile)))}");

                var open = Walk(mapUid, grid, outerStarts);
                var coreRoomTiles = core.CoreRooms.SelectMany(roomIndex => dungeon.Rooms[roomIndex].Tiles);
                Assert.That(coreRoomTiles.Any(open.Contains), Is.True, $"seed {seed}: no core room can be walked to even through the connectors");
            });
        }
    }

    /// <summary>
    ///     A connector room has exactly the two doors its prototype declares, where the prototype puts them on the room
    ///         (turned however it was placed), the outer one just outside the core and the inner one inside it.
    /// </summary>
    [Test]
    public async Task ConnectorsUseTheirDeclaredDoors()
    {
        var joinedSeen = false;

        // The test configs, and the raid configs with the door tables they really use.
        foreach (var configId in new[] { _cored, _coredThree }.Concat(SealedConfigs))
        {
            var config = SProtoMan.Index(configId);

            foreach (var seed in Seeds)
            {
                await Generate(config, seed, inspect: (mapUid, dungeons) =>
                {
                    var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                    var (dungeon, core) = SingleCore(dungeons, seed);
                    Assert.That(core.Connectors, Is.Not.Empty, $"{configId} seed {seed}: no connector was placed");

                    foreach (var connector in core.Connectors)
                    {
                        var room = dungeon.Rooms[connector.Room];
                        var prototype = SProtoMan.Index(connector.Prototype);
                        var where = $"{configId} seed {seed}: connector {connector.Prototype} at {room.Bounds}";

                        // A door no corridor could reach is walled, and the connector is not joined.
                        Assert.That(room.Entrances, Is.SubsetOf(new[] { connector.OuterDoor, connector.InnerDoor }),
                            $"{where} has doors other than its two");
                        if (connector.Joined)
                            Assert.That(room.Entrances, Has.Count.EqualTo(2), $"{where} is joined but has lost a door");
                        joinedSeen |= connector.Joined;
                        Assert.That(DeclaredDoorsMatch(room, SProtoMan.Index(prototype.Room).Size, prototype, connector.OuterDoor, connector.InnerDoor), Is.True,
                            $"{where}: doors {connector.OuterDoor} and {connector.InnerDoor} are not where {prototype.ID} declares them");
                        Assert.That(core.DepthOf(connector.OuterDoor), Is.EqualTo(-1), $"{where}: the outer door is not just outside the core");
                        Assert.That(core.Contains(connector.InnerDoor), Is.True, $"{where}: the inner door is not inside the core");
                        foreach (var door in room.Entrances)
                        {
                            Assert.That(HasDoor(mapUid, grid, door), Is.True, $"{where}: door tile {door} holds no door: {Describe(mapUid, door)}");
                        }
                    }
                });
            }
        }

        Assert.That(joinedSeen, Is.True, "no connector was joined, so where its doors go is untested");
    }

    /// <summary>
    ///     As many connectors as the layer asks for, each on a different side of the core while there are sides left.
    /// </summary>
    [Test]
    public async Task ConnectorCountFollowsData()
    {
        var config = SProtoMan.Index(_coredThree);
        var wanted = config.Layers.OfType<KsCoreDunGen>().Single().MaxConnectors;

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, inspect: (_, dungeons) =>
            {
                var (_, core) = SingleCore(dungeons, seed);
                Assert.That(core.Connectors, Has.Count.EqualTo(wanted), $"seed {seed}: wrong number of connectors");
                Assert.That(core.Connectors.Select(connector => connector.Outward).Distinct().Count(), Is.EqualTo(wanted),
                    $"seed {seed}: connectors share a side while sides were left ({string.Join(", ", core.Connectors.Select(connector => connector.Outward))})");
            });
        }
    }

    /// <summary>
    ///     Content: seen in a raid, a connector of this config and seed whose inner door no core corridor could reach,
    ///         as every corridor door of the core opened beyond the link passages between its rooms. The core's rooms must
    ///         get a door a corridor to it can start from, rather than the connector being walled up.
    /// </summary>
    [Test]
    public async Task BoxedInConnectorIsJoined()
    {
        const int seed = 1000;

        await Generate(SProtoMan.Index(_sealedExperiment), seed, isSealed: true, inspect: (_, dungeons) =>
        {
            var (_, core) = SingleCore(dungeons, seed);
            Assert.That(core.Connectors, Is.Not.Empty, "no connector was placed");

            foreach (var connector in core.Connectors)
            {
                Assert.That(connector.Joined, Is.True, $"connector {connector.Prototype} (room {connector.Room}, inner door {connector.InnerDoor}) is not joined");
            }
        });
    }

    /// <summary>
    ///     Outer rooms and corridors stay outside the core's square, core corridors inside it, and nothing joins the
    ///         two but connector rooms: every link is between rooms of one region, every corridor between doors on one
    ///         side of the edge.
    /// </summary>
    [Test]
    public async Task RegionsDoNotMix()
    {
        var config = SProtoMan.Index(_cored);
        var sawCoreCorridor = false;

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, inspect: (_, dungeons) =>
            {
                var (dungeon, core) = SingleCore(dungeons, seed);

                for (var roomIndex = 0; roomIndex < dungeon.Rooms.Count; roomIndex++)
                {
                    var region = dungeon.KsRegionOf(roomIndex);
                    foreach (var tile in dungeon.Rooms[roomIndex].Tiles)
                    {
                        if (region == KsDungeonRegion.Outer)
                            Assert.That(core.Contains(tile), Is.False, $"seed {seed}: outer room tile {tile} is inside the core");
                        else
                            Assert.That(core.Contains(tile), Is.True, $"seed {seed}: {region} room tile {tile} is outside the core");
                    }
                }

                foreach (var tile in dungeon.CorridorTiles)
                {
                    var isCore = core.CoreCorridorTiles.Contains(tile);
                    Assert.That(core.Contains(tile), Is.EqualTo(isCore),
                        isCore ? $"seed {seed}: core corridor tile {tile} is outside the core" : $"seed {seed}: outer corridor tile {tile} is inside the core");
                }

                sawCoreCorridor |= core.CoreCorridorTiles.Count > 0;

                foreach (var connection in dungeon.KsConnections)
                {
                    Assert.That(core.Contains(connection.DoorA), Is.EqualTo(core.Contains(connection.DoorB)),
                        $"seed {seed}: {connection.Kind} from {connection.DoorA} to {connection.DoorB} crosses the core's edge");

                    if (connection.Kind != KsDungeonConnectionKind.Link)
                        continue;

                    Assert.That(dungeon.KsRegionOf(connection.RoomA), Is.EqualTo(dungeon.KsRegionOf(connection.RoomB)),
                        $"seed {seed}: a link joins rooms of different regions");
                    Assert.That(dungeon.KsRegionOf(connection.RoomA), Is.Not.EqualTo(KsDungeonRegion.Connector),
                        $"seed {seed}: a link was made to a connector room");
                }
            });
        }

        Assert.That(sawCoreCorridor, Is.True, "no core had corridors, so the core side is untested");
    }

    /// <summary>
    ///     A region look is read: a config whose only difference from <see cref="_network"/> is an outer look has that
    ///         look's floor on its corridors and, being wider, more of them.
    /// </summary>
    [Test]
    public async Task RegionLookSetsTheCorridors()
    {
        var look = SProtoMan.Index(_regionLook).Layers.OfType<KsCorridorNetworkDunGen>().Single().RegionLooks[KsDungeonRegion.Outer];
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var lookTiles = 0;
        var lookCorridorTiles = 0;
        var plainCorridorTiles = 0;

        foreach (var seed in Seeds)
        {
            await Generate(SProtoMan.Index(_network), seed, inspect: (_, dungeons) =>
                plainCorridorTiles += dungeons.Sum(dungeon => dungeon.CorridorTiles.Count));

            await Generate(SProtoMan.Index(_regionLook), seed, inspect: (mapUid, dungeons) =>
            {
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                var mapSystem = Server.System<MapSystem>();
                foreach (var tile in dungeons.SelectMany(dungeon => dungeon.CorridorTiles))
                {
                    lookCorridorTiles++;
                    Assert.That(mapSystem.TryGetTileRef(mapUid, grid, tile, out var tileRef), Is.True);
                    if (tileDefinitionManager[tileRef.Tile.TypeId].ID == look.Tile!.Value.Id)
                        lookTiles++;
                }
            });
        }

        Assert.That(lookTiles, Is.Positive, "no corridor has the look's floor");
        Assert.That(lookCorridorTiles, Is.GreaterThan(plainCorridorTiles), "the look's width did not widen the corridors");
    }

    /// <summary>
    ///     The core has its own look: its corridors have the config's core floor, and every wall beside its floor is
    ///         the dressing layer's wall, none of the outside's.
    /// </summary>
    [Test]
    public async Task CoreLooksDifferent()
    {
        var config = SProtoMan.Index(_cored);
        // Core corridors are the network's and the links' passages between core rooms.
        var coreTiles = new[]
        {
            config.Layers.OfType<KsCorridorNetworkDunGen>().Single().CoreTile!.Value.Id,
            config.Layers.OfType<KsRoomLinkDunGen>().Single().CoreTile!.Value.Id,
        };
        var coreWall = config.Layers.OfType<KsCoreDressingDunGen>().Single().Wall;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, inspect: (mapUid, dungeons) =>
            {
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                var mapSystem = Server.System<MapSystem>();
                var (dungeon, core) = SingleCore(dungeons, seed);
                var coreFloor = new HashSet<Vector2i>(core.CoreCorridorTiles);
                foreach (var roomIndex in core.CoreRooms)
                {
                    coreFloor.UnionWith(dungeon.Rooms[roomIndex].Tiles);
                }

                foreach (var tile in core.CoreCorridorTiles)
                {
                    Assert.That(mapSystem.TryGetTileRef(mapUid, grid, tile, out var tileRef), Is.True);
                    Assert.That(coreTiles, Does.Contain(tileDefinitionManager[tileRef.Tile.TypeId].ID), $"seed {seed}: core corridor tile {tile} has the wrong floor");
                }

                var coreWalls = 0;
                foreach (var tile in coreFloor)
                {
                    foreach (var side in Sides)
                    {
                        foreach (var prototype in AnchoredPrototypes(mapUid, grid, tile + side))
                        {
                            Assert.That(prototype, Is.Not.EqualTo(_outerWall.Id), $"seed {seed}: an outside wall stands beside core floor: {Describe(mapUid, tile + side)}");

                            if (prototype == coreWall.Id)
                                coreWalls++;
                        }
                    }
                }

                Assert.That(coreWalls, Is.Positive, $"seed {seed}: no core wall beside core floor, so the look is untested");
            });
        }
    }

    /// <summary>
    ///     Content: every core layout a config can pick fits every preset it can be built in (the config's own, and any
    ///         raid theme's in their place), and its slots are sound: inside the square, apart from each other,
    ///         connectors flush with the edge on their outward side, enough of them for the layer's count. No preset
    ///         puts a room pack in its hole.
    /// </summary>
    [Test]
    public async Task CoreFitsTheHole()
    {
        await Server.WaitAssertion(() =>
        {
            var checkedPairs = 0;

            foreach (var config in SProtoMan.EnumeratePrototypes<DungeonConfigPrototype>())
            {
                var coreLayers = config.Layers.OfType<KsCoreDunGen>().ToList();
                if (coreLayers.Count == 0)
                    continue;

                var presets = config.Layers.OfType<PrefabDunGen>().SelectMany(prefab => prefab.Presets).ToHashSet();
                foreach (var theme in SProtoMan.EnumeratePrototypes<KsRaidThemePrototype>())
                {
                    if (theme.Dungeon == config.ID && theme.Presets != null)
                        presets.UnionWith(theme.Presets);
                }

                foreach (var layer in coreLayers)
                {
                    foreach (var coreId in layer.Cores)
                    {
                        var core = SProtoMan.Index(coreId);
                        CheckCoreSlots(config.ID, core, layer);

                        foreach (var presetId in presets)
                        {
                            var preset = SProtoMan.Index(presetId);
                            var where = $"{config.ID}: core {core.ID} in preset {preset.ID}";
                            Assert.That(preset.KsCoreHole, Is.Not.Null, $"{where}: the preset leaves no hole");

                            var hole = preset.KsCoreHole!.Value;
                            Assert.That(hole.Width == hole.Height && hole.Width % 2 == 0, Is.True, $"{where}: the hole {hole} is not an even square");
                            Assert.That(core.HalfExtent * 2, Is.LessThanOrEqualTo(hole.Width), $"{where}: the core is bigger than the hole {hole}");

                            foreach (var pack in preset.RoomPacks)
                            {
                                Assert.That(pack.Right <= hole.Left || pack.Left >= hole.Right || pack.Top <= hole.Bottom || pack.Bottom >= hole.Top, Is.True,
                                    $"{where}: room pack {pack} reaches into the hole {hole}");
                            }

                            checkedPairs++;
                        }
                    }
                }
            }

            Assert.That(checkedPairs, Is.Positive, "no config builds a core, so nothing was checked");
        });
    }

    /// <summary>
    ///     Every preset with a belt, the raid's and the tests', passes <see cref="KsDungeonSectors.Validate"/>; one with
    ///         an outer slot moved across an axis does not.
    /// </summary>
    [Test]
    public async Task SectorPresetsAreSound()
    {
        await Server.WaitAssertion(() =>
        {
            var checkedPresets = new List<string>();

            foreach (var preset in SProtoMan.EnumeratePrototypes<DungeonPresetPrototype>())
            {
                if (preset.KsBelt == null || preset.ID == _brokenSectorPreset.Id)
                    continue;

                Assert.That(KsDungeonSectors.Validate(preset), Is.Empty, $"preset {preset.ID} is not a sound sectored preset");
                checkedPresets.Add(preset.ID);
            }

            Assert.That(checkedPresets, Does.Contain(_sectorPreset.Id), "the test's own sectored preset was not checked");
            Assert.That(KsDungeonSectors.Validate(SProtoMan.Index(_brokenSectorPreset)), Is.Not.Empty,
                "a preset with a slot across an axis passed the check");
        });
    }

    /// <summary>
    ///     Over seeds: as many gates as the layer's ranges allow and its draw planned, for the belt and each bulkhead;
    ///         every belt gate far enough round the core from every connector and from the other belt gates; each gate
    ///         room's doors where its connector room declares them, one in each of its wall's two areas, and no others.
    /// </summary>
    [Test]
    public async Task GatesFollowData()
    {
        var joinedSeen = false;

        foreach (var configId in new[] { _sectored, _sectoredRing20 })
        {
            var config = SProtoMan.Index(configId);
            var layer = config.Layers.OfType<KsSectorDunGen>().Single();

            foreach (var seed in SectorSeeds)
            {
                await Generate(config, seed, inspect: (mapUid, dungeons) =>
                {
                    var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                    var (dungeon, core) = SingleCore(dungeons, seed);
                    var where = $"{configId} seed {seed}";
                    Assert.That(dungeon.KsSectors, Is.Not.Null, $"{where}: no sectors were recorded");
                    var sectors = dungeon.KsSectors!;
                    Assert.That(sectors.Quartered, Is.True, $"{where}: the map is not quartered");

                    var beltGates = sectors.Gates.Where(gate => gate.Wall == KsGateWall.Belt).ToList();
                    Assert.That(sectors.PlannedBeltGates, Is.InRange(layer.MinBeltGates, layer.MaxBeltGates), $"{where}: belt gates planned outside the layer's range");
                    Assert.That(beltGates, Has.Count.EqualTo(sectors.PlannedBeltGates), $"{where}: belt gates built differ from those planned");

                    for (var bulkhead = 0; bulkhead < 4; bulkhead++)
                    {
                        var planned = sectors.PlannedBulkheadGates[bulkhead];
                        Assert.That(planned, Is.InRange(layer.MinBulkheadGates, layer.MaxBulkheadGates), $"{where}: bulkhead {bulkhead} planned outside the layer's range");
                        Assert.That(sectors.Gates.Count(gate => gate.Wall == KsGateWall.Bulkhead && gate.Bulkhead == bulkhead), Is.EqualTo(planned),
                            $"{where}: bulkhead {bulkhead} has a different number of gates from its plan");
                    }

                    var centre = new Vector2((core.Bounds.Left + core.Bounds.Right) / 2, (core.Bounds.Bottom + core.Bounds.Top) / 2);
                    Angle BearingOf(Vector2 point) => (point - centre).ToAngle();
                    double Apart(Angle a, Angle b) => Math.Abs(Angle.ShortestDistance(a, b).Degrees);

                    foreach (var gate in beltGates)
                    {
                        var bearing = BearingOf(dungeon.Rooms[gate.Room].Center);

                        foreach (var connector in core.Connectors)
                        {
                            Assert.That(Apart(bearing, BearingOf(connector.OuterDoor + new Vector2(0.5f, 0.5f))), Is.GreaterThanOrEqualTo(layer.MinConnectorAngle.Degrees),
                                $"{where}: belt gate {gate.Room} is too close round the core to connector {connector.Room}");
                        }

                        foreach (var other in beltGates)
                        {
                            if (other.Room != gate.Room)
                            {
                                Assert.That(Apart(bearing, BearingOf(dungeon.Rooms[other.Room].Center)), Is.GreaterThanOrEqualTo(layer.MinBeltGateAngle.Degrees),
                                    $"{where}: belt gates {gate.Room} and {other.Room} are too close round the core");
                            }
                        }
                    }

                    foreach (var gate in sectors.Gates)
                    {
                        var room = dungeon.Rooms[gate.Room];
                        var prototype = SProtoMan.Index(gate.Prototype);
                        var gateWhere = $"{where}: {gate.Wall} gate {gate.Prototype} at {room.Bounds}";

                        Assert.That(dungeon.KsRegionOf(gate.Room), Is.EqualTo(KsDungeonRegion.Gate), $"{gateWhere} is not in the gate region");
                        Assert.That(room.Entrances, Is.SubsetOf(new[] { gate.DoorA, gate.DoorB }), $"{gateWhere} has doors other than its two");
                        if (gate.Joined)
                            Assert.That(room.Entrances, Has.Count.EqualTo(2), $"{gateWhere} is joined but has lost a door");
                        joinedSeen |= gate.Joined;

                        var declared = DeclaredDoorsMatch(room, SProtoMan.Index(prototype.Room).Size, prototype, gate.DoorA, gate.DoorB) ||
                                       DeclaredDoorsMatch(room, SProtoMan.Index(prototype.Room).Size, prototype, gate.DoorB, gate.DoorA);
                        Assert.That(declared, Is.True, $"{gateWhere}: doors {gate.DoorA} and {gate.DoorB} are not where {prototype.ID} declares them");

                        var areaA = sectors.AreaAt(gate.DoorA);
                        var areaB = sectors.AreaAt(gate.DoorB);
                        Assert.That((areaA, areaB), Is.EqualTo((gate.AreaA, gate.AreaB)), $"{gateWhere}: recorded areas differ from where its doors are");

                        if (gate.Wall == KsGateWall.Belt)
                        {
                            Assert.That(areaA.Region == KsDungeonRegion.Outer && areaA.Sector >= 0 && areaB == KsDungeonArea.Belt, Is.True,
                                $"{gateWhere}: doors in {areaA} and {areaB}, not a sector and the belt");
                        }
                        else
                        {
                            Assert.That(areaA.Region == KsDungeonRegion.Outer && areaB.Region == KsDungeonRegion.Outer &&
                                        KsDungeonSectors.BulkheadBetween(areaA.Sector, areaB.Sector) == gate.Bulkhead, Is.True,
                                $"{gateWhere}: doors in {areaA} and {areaB}, not the two sectors of bulkhead {gate.Bulkhead}");
                        }

                        foreach (var tile in room.Tiles)
                        {
                            var area = sectors.AreaAt(tile);
                            Assert.That(area == areaA || area == areaB, Is.True, $"{gateWhere}: room tile {tile} is in {area}, beyond its doors' areas");
                        }

                        foreach (var door in room.Entrances)
                        {
                            Assert.That(HasDoor(mapUid, grid, door), Is.True, $"{gateWhere}: door tile {door} holds no door: {Describe(mapUid, door)}");
                        }
                    }
                });
            }
        }

        Assert.That(joinedSeen, Is.True, "no gate was joined, so where its doors go is untested");
    }

    /// <summary>
    ///     Over seeds on the sectored test config: every room but connectors and gates lies in one area; every link
    ///         joins two rooms of one area, its passage inside that area and, outside the core, touching no other;
    ///         every corridor, spur and loop runs between two doors in one area; and no corridor floor comes within
    ///         two tiles of another area, but by the lanes straight out of connector and gate doors. Connector and gate
    ///         rooms are the only floor between areas.
    /// </summary>
    [Test]
    public async Task NoConnectionCrossesAWall()
    {
        var config = SProtoMan.Index(_sectored);
        var network = config.Layers.OfType<KsCorridorNetworkDunGen>().Single();

        // How far a lane runs out of a connector or gate door: the band corridors keep from another area, half the
        // widest corridor and a tile for its wall.
        var laneReach = (int) Math.Ceiling(Math.Max(network.Width, network.CoreWidth ?? network.Width) / 2f) + 1;

        // A corridor's floor keeps room on its own side for its wall and a tile of void, so two areas' walls never touch.
        const int floorClearance = 3;

        var corridorAreas = new HashSet<KsDungeonArea>();
        var sawLink = false;

        foreach (var seed in SectorSeeds)
        {
            await Generate(config, seed, inspect: (_, dungeons) =>
            {
                var (dungeon, core) = SingleCore(dungeons, seed);
                var where = $"seed {seed}";
                Assert.That(dungeon.KsSectors, Is.Not.Null, $"{where}: no sectors were recorded");
                var sectors = dungeon.KsSectors!;

                for (var roomIndex = 0; roomIndex < dungeon.Rooms.Count; roomIndex++)
                {
                    if (dungeon.KsRegionOf(roomIndex) is KsDungeonRegion.Connector or KsDungeonRegion.Gate)
                        continue;

                    var area = dungeon.KsAreaOf(roomIndex);
                    var strays = dungeon.Rooms[roomIndex].Tiles.Where(tile => sectors.AreaAt(tile) != area).ToList();
                    Assert.That(strays, Is.Empty, $"{where}: room {roomIndex} of {area} has tiles in other areas, at {string.Join(", ", strays.Take(5))}");
                }

                var fixedDoors = new List<Vector2i>();
                foreach (var connector in core.Connectors)
                {
                    fixedDoors.Add(connector.OuterDoor);
                    fixedDoors.Add(connector.InnerDoor);
                }

                foreach (var gate in sectors.Gates)
                {
                    fixedDoors.Add(gate.DoorA);
                    fixedDoors.Add(gate.DoorB);
                }

                var passageTiles = new HashSet<Vector2i>();

                foreach (var connection in dungeon.KsConnections)
                {
                    var areaA = sectors.AreaAt(connection.DoorA);
                    var areaB = sectors.AreaAt(connection.DoorB);
                    Assert.That(areaA, Is.EqualTo(areaB),
                        $"{where}: {connection.Kind} from {connection.DoorA} ({areaA}) to {connection.DoorB} ({areaB}) crosses between areas");

                    if (connection.Kind != KsDungeonConnectionKind.Link)
                    {
                        corridorAreas.Add(areaA);
                        continue;
                    }

                    sawLink = true;
                    var linkArea = dungeon.KsAreaOf(connection.RoomA);
                    Assert.That(dungeon.KsAreaOf(connection.RoomB), Is.EqualTo(linkArea), $"{where}: a link joins rooms of {linkArea} and {dungeon.KsAreaOf(connection.RoomB)}");
                    Assert.That(linkArea.Region is KsDungeonRegion.Connector or KsDungeonRegion.Gate, Is.False, $"{where}: a link was made to a {linkArea.Region} room");

                    // The passage: the straight run strictly between its two doors.
                    var step = connection.DoorB - connection.DoorA;
                    var length = Math.Abs(step.X) + Math.Abs(step.Y);
                    if (length == 0)
                        continue;

                    step = new Vector2i(Math.Sign(step.X), Math.Sign(step.Y));
                    for (var k = 1; k < length; k++)
                    {
                        var tile = connection.DoorA + step * k;
                        passageTiles.Add(tile);
                        Assert.That(sectors.AreaAt(tile), Is.EqualTo(linkArea), $"{where}: link passage tile {tile} of {linkArea} is in {sectors.AreaAt(tile)}");

                        if (linkArea.Region != KsDungeonRegion.Core)
                            Assert.That(sectors.DistanceToOtherArea(tile), Is.GreaterThan(1), $"{where}: link passage tile {tile} of {linkArea} touches another area");
                    }
                }

                foreach (var tile in dungeon.CorridorTiles)
                {
                    if (passageTiles.Contains(tile) || fixedDoors.Any(door => Math.Max(Math.Abs(tile.X - door.X), Math.Abs(tile.Y - door.Y)) <= laneReach))
                        continue;

                    Assert.That(sectors.DistanceToOtherArea(tile), Is.GreaterThanOrEqualTo(floorClearance),
                        $"{where}: corridor tile {tile} in {sectors.AreaAt(tile)} is {sectors.DistanceToOtherArea(tile)} from another area");
                }
            });
        }

        Assert.That(sawLink, Is.True, "no link was made, so links are untested");
        Assert.That(corridorAreas, Has.Count.EqualTo(6), $"corridors ran in only {string.Join(", ", corridorAreas)}, so the rest are untested");
    }

    /// <summary>
    ///     Over seeds on the sectored test config: a walk from the rooms of one area, with every connector and gate room
    ///         and its doors shut, never leaves that area. Control: with them open, a walk reaches every area the
    ///         joined connectors and gates link to its own, and on some seed that is all six.
    /// </summary>
    [Test]
    public async Task AreasAreEnclosed()
    {
        var config = SProtoMan.Index(_sectored);
        var sawAllJoined = false;

        foreach (var seed in SectorSeeds)
        {
            await Generate(config, seed, inspect: (mapUid, dungeons) =>
            {
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                var (dungeon, core) = SingleCore(dungeons, seed);
                var where = $"seed {seed}";
                Assert.That(dungeon.KsSectors, Is.Not.Null, $"{where}: no sectors were recorded");
                var sectors = dungeon.KsSectors!;

                var shutTiles = new HashSet<Vector2i>();
                var crossings = new List<(KsDungeonArea, KsDungeonArea)>();

                foreach (var connector in core.Connectors)
                {
                    shutTiles.UnionWith(dungeon.Rooms[connector.Room].Tiles);
                    shutTiles.Add(connector.OuterDoor);
                    shutTiles.Add(connector.InnerDoor);

                    if (connector.Joined)
                        crossings.Add((sectors.AreaAt(connector.OuterDoor), sectors.AreaAt(connector.InnerDoor)));
                }

                foreach (var gate in sectors.Gates)
                {
                    shutTiles.UnionWith(dungeon.Rooms[gate.Room].Tiles);
                    shutTiles.Add(gate.DoorA);
                    shutTiles.Add(gate.DoorB);

                    if (gate.Joined)
                        crossings.Add((gate.AreaA, gate.AreaB));
                }

                var startsByArea = new Dictionary<KsDungeonArea, List<Vector2i>>();

                for (var roomIndex = 0; roomIndex < dungeon.Rooms.Count; roomIndex++)
                {
                    if (dungeon.KsRegionOf(roomIndex) is KsDungeonRegion.Connector or KsDungeonRegion.Gate)
                        continue;

                    var area = dungeon.KsAreaOf(roomIndex);
                    if (!startsByArea.TryGetValue(area, out var starts))
                        startsByArea[area] = starts = new List<Vector2i>();

                    starts.AddRange(dungeon.Rooms[roomIndex].Tiles.Where(tile => CanStand(mapUid, grid, tile)));
                }

                Assert.That(startsByArea, Has.Count.EqualTo(6), $"{where}: rooms in only {string.Join(", ", startsByArea.Keys)}");

                foreach (var (area, starts) in startsByArea)
                {
                    var shut = Walk(mapUid, grid, starts, blocked: shutTiles);
                    var strays = shut.Where(tile => sectors.AreaAt(tile) != area).ToList();
                    Assert.That(strays, Is.Empty,
                        $"{where}: {area} is walked out of around its gates and connectors at {string.Join(", ", strays.Take(5).Select(tile => $"{sectors.AreaAt(tile)} {Describe(mapUid, tile)}"))}");
                }

                // The areas the joined crossings link to the first area, and those a walk with them open reaches.
                var (firstArea, firstStarts) = startsByArea.First();
                var linked = new HashSet<KsDungeonArea> { firstArea };
                for (var grown = true; grown;)
                {
                    grown = false;
                    foreach (var (areaA, areaB) in crossings)
                    {
                        if (linked.Contains(areaA) != linked.Contains(areaB))
                            grown |= linked.Add(areaA) | linked.Add(areaB);
                    }
                }

                var open = Walk(mapUid, grid, firstStarts);
                var reached = open.Select(sectors.AreaAt).ToHashSet();
                Assert.That(reached, Is.SupersetOf(linked), $"{where}: from {firstArea}, joined gates and connectors link {string.Join(", ", linked)} but a walk reaches {string.Join(", ", reached)}");
                sawAllJoined |= linked.Count == startsByArea.Count;
            });
        }

        Assert.That(sawAllJoined, Is.True, "no seed had every area joined, so the walk through gates is untested");
    }

    private static void CheckCoreSlots(string configId, KsDungeonCorePrototype core, KsCoreDunGen layer)
    {
        var where = $"{configId}: core {core.ID}";
        var halfExtent = core.HalfExtent;
        var square = new Box2i(-halfExtent, -halfExtent, halfExtent, halfExtent);
        var claimed = new Dictionary<Vector2i, string>();

        Assert.That(core.Rooms, Is.Not.Empty, $"{where} has no room slot");
        Assert.That(core.Connectors, Has.Count.AtLeast(layer.MaxConnectors), $"{where} has fewer connector slots than the layer may want");
        Assert.That(core.Rooms.Count(slot => slot.Role == KsDungeonCoreRoomRole.Generator), Is.AtMost(1), $"{where} has more than one generator slot");

        void Claim(Box2i bounds, string what)
        {
            Assert.That(bounds.Left >= square.Left && bounds.Bottom >= square.Bottom && bounds.Right <= square.Right && bounds.Top <= square.Top, Is.True,
                $"{where}: {what} {bounds} is not inside the core");

            for (var x = bounds.Left; x < bounds.Right; x++)
            {
                for (var y = bounds.Bottom; y < bounds.Top; y++)
                {
                    Assert.That(claimed.TryAdd(new Vector2i(x, y), what), Is.True, $"{where}: {what} {bounds} overlaps {claimed.GetValueOrDefault(new Vector2i(x, y))}");
                }
            }
        }

        foreach (var slot in core.Rooms)
        {
            Claim(slot.Bounds, "room slot");
        }

        foreach (var slot in core.Connectors)
        {
            Claim(slot.Bounds, "connector slot");

            var flush = slot.Outward switch
            {
                Direction.North => slot.Bounds.Top == square.Top,
                Direction.South => slot.Bounds.Bottom == square.Bottom,
                Direction.East => slot.Bounds.Right == square.Right,
                Direction.West => slot.Bounds.Left == square.Left,
                _ => false,
            };

            Assert.That(flush, Is.True, $"{where}: connector slot {slot.Bounds} is not flush with the core's {slot.Outward} edge");
        }
    }

    /// <summary>
    ///     The one dungeon with a core, and its core.
    /// </summary>
    private static (Dungeon Dungeon, KsDungeonCore Core) SingleCore(List<Dungeon> dungeons, int seed)
    {
        var cored = dungeons.Where(dungeon => dungeon.KsCore != null).ToList();
        Assert.That(cored, Has.Count.EqualTo(1), $"seed {seed}: expected one dungeon with a core");
        return (cored[0], cored[0].KsCore!);
    }

    /// <summary>
    ///     Whether a connector room's two doors are where its prototype declares them, for some quarter turn of the room
    ///         that fits its bounds: the tile just beyond the declared edge tile, worked out here from the prototype
    ///         alone.
    /// </summary>
    private static bool DeclaredDoorsMatch(DungeonRoom room, Vector2i size, KsDungeonConnectorRoomPrototype prototype, Vector2i outerDoor, Vector2i innerDoor)
    {
        var min = room.Bounds.BottomLeft;
        var worldSize = room.Bounds.Size + Vector2i.One; // Bounds are inclusive

        for (var turns = 0; turns < 4; turns++)
        {
            var turnedSize = turns % 2 == 0 ? size : new Vector2i(size.Y, size.X);
            if (turnedSize != worldSize)
                continue;

            Vector2i ToWorld(Vector2i local) => turns switch
            {
                0 => min + local,
                1 => min + new Vector2i(size.Y - 1 - local.Y, local.X),
                2 => min + new Vector2i(size.X - 1 - local.X, size.Y - 1 - local.Y),
                _ => min + new Vector2i(local.Y, size.X - 1 - local.X),
            };

            if (ToWorld(DoorLocal(prototype.Outer, size)) == outerDoor && ToWorld(DoorLocal(prototype.Inner, size)) == innerDoor)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     A declared door in the room's own tiles, as drawn: just beyond its edge.
    /// </summary>
    private static Vector2i DoorLocal(KsConnectorDoor door, Vector2i size)
    {
        return door.Side switch
        {
            Direction.South => new Vector2i(door.Offset, -1),
            Direction.North => new Vector2i(door.Offset, size.Y),
            Direction.West => new Vector2i(-1, door.Offset),
            _ => new Vector2i(size.X, door.Offset),
        };
    }

    private List<string> AnchoredPrototypes(EntityUid mapUid, MapGridComponent grid, Vector2i tile)
    {
        var prototypes = new List<string>();
        var anchored = Server.System<MapSystem>().GetAnchoredEntities(mapUid, grid, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            prototypes.Add(SEntMan.GetComponent<MetaDataComponent>(anchoredUid.Value).EntityPrototype?.ID ?? "?");
        }

        return prototypes;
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
    ///     Every tile a walking mob reaches from <paramref name="startTiles"/>, never stepping onto
    ///         <paramref name="blocked"/>.
    /// </summary>
    private HashSet<Vector2i> Walk(EntityUid mapUid, MapGridComponent grid, IEnumerable<Vector2i> startTiles, HashSet<Vector2i>? blocked = null)
    {
        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();

        foreach (var tile in startTiles)
        {
            if (blocked?.Contains(tile) != true && reached.Add(tile))
                queue.Enqueue(tile);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Sides)
            {
                var next = tile + offset;

                if (!reached.Contains(next) && blocked?.Contains(next) != true && CanStand(mapUid, grid, next))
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
