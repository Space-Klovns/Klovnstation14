#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Server.Radiation.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared.Radiation.Components;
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
///     Hot rooms, on a hand-built facility with its own source, loot and signs: a corridor with a room in the middle of
///         it (the only way to the east, so never hot) and two dead-end rooms off the east end (a small one and a large
///         one). The dead ends are soaked, with sources inside, the loot of the hot table, a sign at each door, and
///         a radiation danger over every tile; the room in the way is left alone; and destroying the sources cools a room.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidHazardSystem))]
public sealed class KsRaidHotRoomTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeHot";
    private readonly EntProtoId _wallPrototype = "KsTestHotRoomWall";
    private readonly EntProtoId _doorPrototype = "AirlockGlass";
    private readonly EntProtoId _lootPrototype = "KsTestHotRoomLoot";
    private readonly EntProtoId _signPrototype = "KsTestHotRoomSign";
    private readonly EntProtoId _mobPrototype = "KsTestHotRoomMob";

    private const int Right = 40;
    private const int Top = 14;
    private const int LootRolls = 2;
    private const int SourcesInLargeRoom = 2;

    private const int RoomThrough = 0;
    private const int RoomSmall = 1;
    private const int RoomLarge = 2;

    private static readonly Vector2i Insertion = new(1, 5);

    // Doors: one to each side of the room in the way, one into each dead end.
    private static readonly Vector2i DoorWest = new(9, 5);
    private static readonly Vector2i DoorEast = new(15, 5);
    private static readonly Vector2i DoorSmall = new(22, 4);
    private static readonly Vector2i DoorLarge = new(22, 6);

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestHotRoomWall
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
  id: KsTestHotRoomLoot

- type: entity
  id: KsTestHotRoomSign
  components:
  - type: WallMount
  - type: Transform

- type: entity
  id: KsTestHotRoomMob
  components:
  - type: Transform
  - type: RadiationReceiver

- type: entityTable
  id: KsTestHotRoomLootTable
  table: !type:AllSelector
    children:
    - id: KsTestHotRoomLoot

- type: ksRaidTheme
  id: KsTestRaidThemeHot
  dungeon: KsTestRaidConfigNarrow
  zones:
  - hotRooms:
      source: KsRaidHotSource
      sourcesPerRoom: 2
      loot: KsTestHotRoomLootTable
      lootRolls: 2
      doorSign: KsTestHotRoomSign
      minPerGroup: 3
      maxPerGroup: 3
      minFreeTiles: 12
";

    private sealed class Facility
    {
        public Entity<KsRaidMapComponent> RaidMap;
        public Entity<MapGridComponent> Grid;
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

    private async Task<Facility> Build()
    {
        var testMap = await Pair.CreateTestMap();
        var facility = new Facility { Grid = testMap.Grid };

        var rooms = new List<KsRaidRoom>
        {
            MakeRoom(10, 3, 14, 7),     // in the way
            MakeRoom(20, 0, 25, 3),     // small dead end
            MakeRoom(20, 7, 28, 12),    // large dead end
        };

        var floor = new HashSet<Vector2i>();
        for (var x = 1; x <= 30; x++)
        {
            floor.Add(new Vector2i(x, 5));
        }

        foreach (var room in rooms)
        {
            floor.UnionWith(room.Tiles);
        }

        var doors = new HashSet<Vector2i> { DoorWest, DoorEast, DoorSmall, DoorLarge };
        floor.ExceptWith(doors);

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var raidMapComponent = SEntMan.AddComponent<KsRaidMapComponent>(testMap.MapUid);
            facility.RaidMap = (testMap.MapUid, raidMapComponent);

            for (var x = 0; x <= Right; x++)
            {
                for (var y = 0; y <= Top; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(testMap.Grid, tile, testMap.Tile.Tile);
                    var coordinates = mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile);
                    if (doors.Contains(tile))
                        SEntMan.SpawnAtPosition(_doorPrototype, coordinates);
                    else if (!floor.Contains(tile))
                        SEntMan.SpawnAtPosition(_wallPrototype, coordinates);

                    if (floor.Contains(tile) || doors.Contains(tile))
                        raidMapComponent.Distance.Add(tile, x);
                }
            }

            raidMapComponent.Rooms.AddRange(rooms);
            raidMapComponent.InsertionTiles.Add(Insertion);
        });

        await Pair.RunTicksSync(2);
        return facility;
    }

    private void Place(Facility facility, int seed)
    {
        var theme = Server.ProtoMan.Index(_theme);
        SEntMan.System<KsRaidHazardSystem>().Place(facility.RaidMap, facility.Grid, theme, new System.Random(seed));
    }

    private List<EntityUid> GetSourcesIn(KsRaidRoom room)
    {
        var sources = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<RadiationSourceComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            var tile = SEntMan.System<SharedMapSystem>().CoordinatesToTile(
                transformComponent.GridUid!.Value,
                SComp<MapGridComponent>(transformComponent.GridUid.Value),
                transformComponent.Coordinates);
            if (room.Tiles.Contains(tile))
                sources.Add(uid);
        }

        return sources;
    }

    private List<Vector2i> GetTilesOf(Facility facility, EntProtoId prototype)
    {
        var tiles = new List<Vector2i>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent))
        {
            if (metaDataComponent.EntityPrototype?.ID == prototype.Id)
                tiles.Add(TileOf(facility, uid));
        }

        return tiles;
    }

    /// <summary>
    ///     Whether NPCs are told to keep off the tile for its radiation.
    /// </summary>
    private bool IsRadiating(Facility facility, Vector2i tile)
    {
        var coordinates = SEntMan.System<SharedMapSystem>().GridTileToLocal(facility.Grid.Owner, facility.Grid.Comp, tile);
        return (SEntMan.System<PathfindingSystem>().GetDangersAt(coordinates).Posed & NpcTileDangerKind.Radiation) != 0;
    }

    private Vector2i TileOf(Facility facility, EntityUid uid)
    {
        return SEntMan.System<SharedMapSystem>().CoordinatesToTile(
            facility.Grid.Owner,
            facility.Grid.Comp,
            SComp<TransformComponent>(uid).Coordinates);
    }

    [Test]
    public async Task HotRoomsAreTheDeadEndsAndNeverTheRoomInTheWay()
    {
        for (var seed = 1; seed <= 6; seed++)
        {
            var facility = await Build();
            await Server.WaitPost(() => Place(facility, seed));
            await Pair.RunTicksSync(2);

            await Server.WaitAssertion(() =>
            {
                var rooms = facility.RaidMap.Comp.Rooms;
                var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                var reservedTiles = hazard.ReservedTiles;

                Assert.Multiple(() =>
                {
                    Assert.That(hazard.HotRooms, Is.EquivalentTo(new[] { RoomSmall, RoomLarge }), $"seed {seed}: the dead ends are hot");
                    Assert.That(rooms[RoomThrough].Hazard, Is.EqualTo(KsRaidRoomHazard.None), $"seed {seed}: the only way east stays cool");
                    Assert.That(rooms[RoomSmall].Hazard & KsRaidRoomHazard.Hot, Is.EqualTo(KsRaidRoomHazard.Hot));
                    Assert.That(rooms[RoomLarge].Hazard & KsRaidRoomHazard.Hot, Is.EqualTo(KsRaidRoomHazard.Hot));
                    Assert.That(reservedTiles, Is.SupersetOf(rooms[RoomSmall].Tiles), "the population keeps off a hot room");
                    Assert.That(reservedTiles, Is.SupersetOf(rooms[RoomLarge].Tiles));
                    Assert.That(rooms[RoomThrough].Tiles.Any(tile => reservedTiles.Contains(tile)), Is.False);
                });
            });

            await Server.WaitPost(() => SEntMan.DeleteEntity(facility.RaidMap.Owner));
            await Pair.RunTicksSync(2);
        }
    }

    [Test]
    public async Task HotRoomsHoldSourcesLootAndSigns()
    {
        var facility = await Build();
        await Server.WaitPost(() => Place(facility, 3));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var rooms = facility.RaidMap.Comp.Rooms;
            var small = GetSourcesIn(rooms[RoomSmall]);
            var large = GetSourcesIn(rooms[RoomLarge]);
            var all = new List<EntityUid>();
            var allQuery = SEntMan.AllEntityQueryEnumerator<RadiationSourceComponent>();
            while (allQuery.MoveNext(out var uid, out _))
            {
                all.Add(uid);
            }

            var loot = GetTilesOf(facility, _lootPrototype);
            var signTiles = GetTilesOf(facility, _signPrototype);

            Assert.Multiple(() =>
            {
                Assert.That(small, Has.Count.EqualTo(1), "a small room has one source");
                Assert.That(large, Has.Count.EqualTo(SourcesInLargeRoom), "a large one has as many as the data allows");
                Assert.That(all, Has.Count.EqualTo(small.Count + large.Count), "no source outside a hot room");
                Assert.That(
                    loot.Count(tile => rooms[RoomSmall].Tiles.Contains(tile)),
                    Is.EqualTo(LootRolls),
                    "the loot of the hot table lies in the small room");
                Assert.That(
                    loot.Count(tile => rooms[RoomLarge].Tiles.Contains(tile)),
                    Is.EqualTo(LootRolls),
                    "and in the large");
                Assert.That(loot, Has.Count.EqualTo(2 * LootRolls), "none anywhere else");
                Assert.That(signTiles, Has.Count.EqualTo(2), "a sign at each door");
                foreach (var door in new[] { DoorSmall, DoorLarge })
                {
                    Assert.That(
                        signTiles.Exists(tile => Math.Abs(tile.X - door.X) + Math.Abs(tile.Y - door.Y) == 1),
                        Is.True,
                        $"a sign beside the door at {door}");
                }
            });
        });
    }

    [Test]
    public async Task NpcsKeepOutOfAHotRoomUntilItsSourcesAreGone()
    {
        var facility = await Build();
        await Server.WaitPost(() => Place(facility, 5));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var rooms = facility.RaidMap.Comp.Rooms;
            foreach (var tile in rooms[RoomSmall].Tiles.Concat(rooms[RoomLarge].Tiles))
            {
                Assert.That(
                    IsRadiating(facility, tile),
                    Is.True,
                    $"a hot room tile {tile} should be impassable to NPCs");
            }

            foreach (var tile in rooms[RoomThrough].Tiles)
            {
                Assert.That(
                    IsRadiating(facility, tile),
                    Is.False,
                    $"the cool room's tile {tile} should be walkable");
            }
        });

        // The small room's one drum is shot apart: that room cools, the other stays hot.
        await Server.WaitPost(() =>
        {
            foreach (var uid in GetSourcesIn(facility.RaidMap.Comp.Rooms[RoomSmall]))
            {
                SEntMan.DeleteEntity(uid);
            }
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var rooms = facility.RaidMap.Comp.Rooms;
            Assert.Multiple(() =>
            {
                Assert.That(
                    rooms[RoomSmall].Tiles.Exists(tile => IsRadiating(facility, tile)),
                    Is.False,
                    "the room whose source is gone is no longer a danger");
                Assert.That(
                    rooms[RoomLarge].Tiles.TrueForAll(tile => IsRadiating(facility, tile)),
                    Is.True,
                    "the other room is");
            });
        });
    }

    [Test]
    public async Task ARoomIsHotOnlyWhileItsSourcesStand()
    {
        var facility = await Build();
        await Server.WaitPost(() => Place(facility, 2));
        await Pair.RunTicksSync(2);

        var insideUid = EntityUid.Invalid;
        var outsideUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var room = facility.RaidMap.Comp.Rooms[RoomSmall];
            var sourceTile = TileOf(facility, GetSourcesIn(room)[0]);
            insideUid = SEntMan.SpawnAtPosition(_mobPrototype, mapSystem.GridTileToLocal(facility.Grid.Owner, facility.Grid.Comp, sourceTile + new Vector2i(0, 1)));
            outsideUid = SEntMan.SpawnAtPosition(_mobPrototype, mapSystem.GridTileToLocal(facility.Grid.Owner, facility.Grid.Comp, Insertion));
        });

        // The radiation system works the receivers out about once a second.
        await RunSeconds(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<RadiationReceiverComponent>(insideUid).CurrentRadiation, Is.GreaterThan(0f), "the mob beside the drum is irradiated");
            Assert.That(
                SComp<RadiationReceiverComponent>(outsideUid).CurrentRadiation,
                Is.LessThan(SComp<RadiationReceiverComponent>(insideUid).CurrentRadiation),
                "the one at the far end of the corridor takes less");
        });

        await Server.WaitPost(() =>
        {
            foreach (var uid in GetSourcesIn(facility.RaidMap.Comp.Rooms[RoomSmall]))
            {
                SEntMan.DeleteEntity(uid);
            }
        });

        await RunSeconds(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<RadiationReceiverComponent>(insideUid).CurrentRadiation, Is.EqualTo(0f), "the room cools once its drum is gone");
        });
    }
}
