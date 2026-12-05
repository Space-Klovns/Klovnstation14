#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     <c>PrefabDunGen</c>'s special rooms and the per-room door rules, through real generation on a sectored preset
///         with the fork's layers (mechanism test, own configs, packs and rooms): a requested room is placed exactly once
///         in its region, its one fixed door is its only door and opens onto a corridor, an ordinary room with allowed
///         sides and a door cap keeps them, a fixed door no corridor reaches is recorded, and an empty request list
///         changes nothing.
/// </summary>
[TestFixture]
[TestOf(typeof(DungeonSystem))]
public sealed class KsSpecialRoomGenerationTest : GameTest
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    private readonly ProtoId<DungeonConfigPrototype> _beltRequest = "KsTestSpecialRoomBelt";
    private readonly ProtoId<DungeonConfigPrototype> _noRequests = "KsTestSpecialRoomNone";
    private readonly ProtoId<DungeonConfigPrototype> _emptyRequests = "KsTestSpecialRoomEmpty";
    private readonly ProtoId<DungeonConfigPrototype> _ruledOrdinary = "KsTestSpecialRoomRuled";
    private readonly ProtoId<DungeonConfigPrototype> _alone = "KsTestSpecialRoomAlone";
    private readonly ProtoId<DungeonRoomPrototype> _fixedRoom = "KsTestSpecialRoomFixed";
    private readonly ProtoId<DungeonRoomPrototype> _ruledRoom = "KsTestSpecialRoomSides";

    private static readonly int[] Seeds = [1, 7, 31337, 2, 3, 4];

    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: Tag
  id: KsTestSpecialRoomRuled

- type: entityTable
  id: KsTestSpecialRoomDoor
  table: !type:AllSelector
    children:
    - id: AirlockGlass

- type: dungeonRoomPack
  id: KsTestSpecialPackTight
  ksOptIn: true
  size: 17,17
  rooms:
  - 0,0,5,17
  - 6,0,11,11
  - 13,0,16,13
  - 6,12,11,17

- type: dungeonRoomPack
  id: KsTestSpecialPackBelt
  ksOptIn: true
  size: 17,7
  rooms:
  - 0,0,7,7
  - 8,0,13,7
  - 14,0,17,7

- type: dungeonRoomPack
  id: KsTestSpecialPackAlone
  ksOptIn: true
  size: 7,7
  rooms:
  - 0,0,7,7

- type: dungeonPreset
  id: KsTestSpecialPresetAlone
  roomPacks:
  - 0,0,7,7

# One door, on the south side one tile from the left: each turn puts it somewhere else.
- type: dungeonRoom
  id: KsTestSpecialRoomFixed
  size: 7,7
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,34
  ksDoors:
  - side: South
    offset: 1

# An ordinary room, drawn among the stock ones of its size: at most one door, on its north side.
- type: dungeonRoom
  id: KsTestSpecialRoomSides
  size: 7,7
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,34
  tags:
  - KsTestSpecialRoomRuled
  ksDoorSides: [ North ]
  ksMaxDoors: 1

- type: dungeonConfig
  id: KsTestSpecialRoomAlone
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestSpecialPresetAlone
    ksPacks:
    - KsTestSpecialPackAlone
    ksSpecialRooms:
    - room: KsTestSpecialRoomFixed
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestSpecialRoomDoor
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
" + SectoredConfigs;

    // The sectored configs differ only in PrefabDunGen's whitelist and requests; the layers after it are the same.
    private const string SectoredConfigs =
        ConfigHead + "KsTestSpecialRoomBelt" + PrefabStart + StockWhitelist + PrefabPacks + BeltRequest + LaterLayers +
        ConfigHead + "KsTestSpecialRoomNone" + PrefabStart + StockWhitelist + PrefabPacks + LaterLayers +
        ConfigHead + "KsTestSpecialRoomEmpty" + PrefabStart + StockWhitelist + PrefabPacks + EmptyRequests + LaterLayers +
        ConfigHead + "KsTestSpecialRoomRuled" + PrefabStart + StockWhitelist + RuledWhitelist + PrefabPacks + LaterLayers;

    private const string ConfigHead = @"
- type: dungeonConfig
  id: ";

    private const string PrefabStart = @"
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:";

    private const string StockWhitelist = @"
      - SalvageExperiment";

    private const string RuledWhitelist = @"
      - KsTestSpecialRoomRuled";

    private const string PrefabPacks = @"
    presets:
    - KsRaidSectorRing20
    ksPacks:
    - KsTestSpecialPackTight
    - KsTestSpecialPackBelt";

    private const string BeltRequest = @"
    ksSpecialRooms:
    - room: KsTestSpecialRoomFixed
      region: Belt";

    private const string EmptyRequests = @"
    ksSpecialRooms: []";

    private const string LaterLayers = @"
  - !type:KsCoreDunGen
    cores:
    - KsCoreCross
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
    maxEntrancesPerRoom: 3
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestSpecialRoomDoor
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
";

    /// <summary>
    ///     Asked for in the belt, the room is placed once per dungeon, in the belt, and is not missing.
    /// </summary>
    [Test]
    public async Task SpecialRoomPlacedOnceInItsRing()
    {
        var config = SProtoMan.Index(_beltRequest);

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, (_, dungeon) =>
            {
                Assert.That(dungeon.KsMissingSpecialRooms, Is.Empty, $"seed {seed}: the room was recorded missing");
                Assert.That(dungeon.KsSpecialRooms, Has.Count.EqualTo(1), $"seed {seed}: special rooms placed");
                Assert.That(dungeon.KsRoomPrototypes.Values.Count(id => id == _fixedRoom), Is.EqualTo(1), $"seed {seed}: rooms placed from the prototype");

                var special = dungeon.KsSpecialRooms[0];
                Assert.That(special.Prototype, Is.EqualTo(_fixedRoom));
                Assert.That(dungeon.KsRoomPrototypes[special.Room], Is.EqualTo(_fixedRoom));
                Assert.That(dungeon.KsSectors, Is.Not.Null, $"seed {seed}: no sectors");

                foreach (var tile in dungeon.Rooms[special.Room].Tiles)
                {
                    Assert.That(dungeon.KsSectors!.AreaAt(tile).Region, Is.EqualTo(KsDungeonRegion.Belt), $"seed {seed}: room tile {tile} outside the belt");
                }
            });
        }
    }

    /// <summary>
    ///     The special room's one door is its declared door, turned with the room; no other door of any layer opens into
    ///         it, no link joins it, and a corridor runs from the door.
    /// </summary>
    [Test]
    public async Task FixedDoorIsTheOnlyDoor()
    {
        var config = SProtoMan.Index(_beltRequest);
        var prototype = SProtoMan.Index(_fixedRoom);

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, (mapUid, dungeon) =>
            {
                var roomIndex = dungeon.KsSpecialRooms.Single().Room;
                var room = dungeon.Rooms[roomIndex];
                var rect = new Box2i(room.Bounds.Left, room.Bounds.Bottom, room.Bounds.Right + 1, room.Bounds.Top + 1);

                var turnedDoors = Enumerable.Range(0, 4)
                    .Select(turn => (Turn: turn, Door: KsRoomRules.TurnDoor(prototype.KsDoors![0], prototype.Size, turn)))
                    .ToList();

                Assert.That(room.Entrances, Has.Count.EqualTo(1), $"seed {seed}: entrances {string.Join(", ", room.Entrances)}");
                var entrance = room.Entrances[0];
                var match = turnedDoors.Where(door => KsRoomRules.DoorTileInRect(door.Door, rect) == entrance).ToList();
                Assert.That(match, Has.Count.EqualTo(1), $"seed {seed}: entrance {entrance} is not the declared door turned with the room {room.Bounds}");

                var doors = DoorsOpeningInto(mapUid, dungeon, room);
                Assert.That(doors, Is.EquivalentTo(new[] { entrance }), $"seed {seed}: doors into the room");
                foreach (var connection in dungeon.KsConnections)
                {
                    if (connection.RoomA != roomIndex && connection.RoomB != roomIndex)
                        continue;

                    Assert.That(connection.Kind, Is.Not.EqualTo(KsDungeonConnectionKind.Link), $"seed {seed}: a link joins the room: {connection}");
                    var door = connection.RoomA == roomIndex ? connection.DoorA : connection.DoorB;
                    Assert.That(door, Is.EqualTo(entrance), $"seed {seed}: a connection reaches the room elsewhere: {connection}");
                }

                var outward = match[0].Door.Side.ToIntVec();
                Assert.That(dungeon.CorridorTiles, Does.Contain(entrance + outward), $"seed {seed}: no corridor past the door {entrance}");
                Assert.That(dungeon.KsUnreachableRooms, Is.Empty, $"seed {seed}: recorded unreachable");
            });
        }
    }

    /// <summary>
    ///     An ordinary room with <c>ksDoorSides: [North]</c> and <c>ksMaxDoors: 1</c>, drawn among the stock rooms, ends
    ///         every placement with at most one door, on the side its north was turned to, whatever the layers that add
    ///         doors (links at every chance, extra corridor entrances at every chance) would have given it.
    /// </summary>
    [Test]
    public async Task RuledOrdinaryRoomKeepsItsSides()
    {
        var config = SProtoMan.Index(_ruledOrdinary);
        var placed = 0;

        foreach (var seed in Seeds)
        {
            await Generate(config, seed, (mapUid, dungeon) =>
            {
                foreach (var (roomIndex, prototypeId) in dungeon.KsRoomPrototypes)
                {
                    if (prototypeId != _ruledRoom)
                        continue;

                    placed++;
                    var room = dungeon.Rooms[roomIndex];
                    Assert.That(dungeon.KsRuledRooms.TryGetValue(roomIndex, out var rules), Is.True, $"seed {seed}: room {room.Bounds} has no rules recorded");
                    Assert.That(rules.AllowedSides, Is.Not.Null.And.Not.EqualTo(DirectionFlag.None), $"seed {seed}: room {room.Bounds} has no allowed side");

                    var doors = DoorsOpeningInto(mapUid, dungeon, room);
                    Assert.That(doors, Has.Count.LessThanOrEqualTo(1), $"seed {seed}: room {room.Bounds} doors {string.Join(", ", doors)}");

                    foreach (var door in doors)
                    {
                        var side = SideOf(room, door);
                        Assert.That(side != null && (rules.AllowedSides!.Value & side.Value.AsFlag()) != 0, Is.True,
                            $"seed {seed}: room {room.Bounds} has a door at {door} ({side}), allowed {rules.AllowedSides}");
                    }
                }
            });
        }

        Assert.That(placed, Is.GreaterThan(0), "the ruled room was never drawn");
    }

    /// <summary>
    ///     A fixed door no corridor can reach (the room alone on its map) is taken away, and the dungeon records the
    ///         room as unreachable for whatever asked for it.
    /// </summary>
    [Test]
    public async Task UnreachedFixedDoorIsRecorded()
    {
        var config = SProtoMan.Index(_alone);

        await Generate(config, Seeds[0], (_, dungeon) =>
        {
            var roomIndex = dungeon.KsSpecialRooms.Single().Room;
            Assert.That(dungeon.Rooms[roomIndex].Entrances, Is.Empty);
            Assert.That(dungeon.KsUnreachableRooms, Is.EqualTo(new[] { roomIndex }));
        });
    }

    /// <summary>
    ///     An empty request list generates exactly what no list does.
    /// </summary>
    [Test]
    public async Task NoRequestsNoChange()
    {
        foreach (var seed in Seeds.Take(3))
        {
            var none = string.Empty;
            var empty = string.Empty;
            await Generate(SProtoMan.Index(_noRequests), seed, (mapUid, dungeon) => none = Fingerprint(mapUid, dungeon));
            await Generate(SProtoMan.Index(_emptyRequests), seed, (mapUid, dungeon) => empty = Fingerprint(mapUid, dungeon));
            Assert.That(empty, Is.EqualTo(none), $"seed {seed}");
        }
    }

    /// <summary>
    ///     Generates one dungeon on a new map and runs <paramref name="inspect"/> on it on the game thread. Fails the
    ///         test if the server logged an error meanwhile (so a missing special room logs a warning).
    /// </summary>
    private async Task Generate(DungeonConfigPrototype config, int seed, Action<EntityUid, Dungeon> inspect)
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

        for (var ticks = 0; ticks < MaxTicksPerDungeon && !task!.IsCompleted; ticks++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(task!.IsCompleted, Is.True, $"{config.ID} seed {seed}: generation did not finish in {MaxTicksPerDungeon} ticks");
        var dungeons = await task;
        await Pair.RunTicksSync(2);

        Assert.That(Pair.ServerLogHandler.FailingLogs, Is.Empty, $"{config.ID} seed {seed}: error logged during generation");
        Assert.That(dungeons, Has.Count.EqualTo(1));

        await Server.WaitAssertion(() => inspect(mapUid, dungeons[0]));
        await Server.WaitPost(() => Server.EntMan.DeleteEntity(mapUid));
    }

    /// <summary>
    ///     Every tile just beyond a room's walls (corners aside) where any layer put a door: an entrance of any room, a
    ///         link's door, a fork-made door, or a door entity standing there.
    /// </summary>
    private List<Vector2i> DoorsOpeningInto(EntityUid mapUid, Dungeon dungeon, DungeonRoom room)
    {
        var tiles = new HashSet<Vector2i>(dungeon.KsDoorTiles);
        tiles.UnionWith(dungeon.Entrances);

        foreach (var other in dungeon.Rooms)
        {
            tiles.UnionWith(other.Entrances);
        }

        foreach (var connection in dungeon.KsConnections)
        {
            tiles.Add(connection.DoorA);
            tiles.Add(connection.DoorB);
        }

        var children = SEntMan.GetComponent<TransformComponent>(mapUid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            if (!SEntMan.HasComponent<DoorComponent>(childUid))
                continue;

            var position = SEntMan.GetComponent<TransformComponent>(childUid).LocalPosition;
            tiles.Add(new Vector2i((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y)));
        }

        return tiles.Where(tile => SideOf(room, tile) != null).OrderBy(tile => tile.X).ThenBy(tile => tile.Y).ToList();
    }

    /// <summary>
    ///     Which side of a room (bounds inclusive) a tile just beyond its walls is on; null for any other tile.
    /// </summary>
    private static Direction? SideOf(DungeonRoom room, Vector2i tile)
    {
        var bounds = room.Bounds;
        var withinX = tile.X >= bounds.Left && tile.X <= bounds.Right;
        var withinY = tile.Y >= bounds.Bottom && tile.Y <= bounds.Top;

        if (withinY && tile.X == bounds.Right + 1)
            return Direction.East;

        if (withinY && tile.X == bounds.Left - 1)
            return Direction.West;

        if (withinX && tile.Y == bounds.Top + 1)
            return Direction.North;

        if (withinX && tile.Y == bounds.Bottom - 1)
            return Direction.South;

        return null;
    }

    /// <summary>
    ///     A hash of everything generated: every tile and its kind, every entity by prototype and position, every room's
    ///         bounds and entrances, the corridor tiles and the fork's connections.
    /// </summary>
    private string Fingerprint(EntityUid mapUid, Dungeon dungeon)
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

        foreach (var room in dungeon.Rooms)
        {
            lines.Add($"room {room.Bounds} {string.Join(";", room.Entrances)}");
        }

        lines.Add("corridors " + string.Join(";", dungeon.CorridorTiles.OrderBy(tile => tile.X).ThenBy(tile => tile.Y)));

        foreach (var connection in dungeon.KsConnections)
        {
            lines.Add($"connection {connection}");
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return Convert.ToHexString(bytes)[..16];
    }
}
