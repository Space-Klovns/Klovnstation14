#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     A hazardous room's doors (a hot room's or a breached compartment's: both mark them through
///         <see cref="KsRaidHazardLightSystem.MarkRoomDoors"/>) are lit by the gate standard (mechanism test, on a
///         hand-classified room and a test light): each door a site of one tile, one light on each side of it, the two
///         on opposite jambs, the jamb alternating from door to door, and none on a side whose jambs have no free floor.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidHazardLightSystem))]
public sealed class KsRaidRoomHazardLightTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestRoomHazardLight
  components:
  - type: Transform
  - type: ApcPowerReceiver
";

    private readonly EntProtoId _light = "KsTestRoomHazardLight";

    /// <summary>
    ///     How far the room's walls stand from its middle; its floor is the square inside them.
    /// </summary>
    private const int WallRing = 3;

    /// <summary>
    ///     How far the floor around the room reaches from its middle.
    /// </summary>
    private const int Extent = WallRing + 3;

    private static readonly Vector2i SouthDoor = new(0, -WallRing);
    private static readonly Vector2i NorthDoor = new(0, WallRing);
    private static readonly Vector2i EastDoor = new(WallRing, 0);

    /// <summary>
    ///     Tables outside the east door, in front of both its jambs: neither floor nor wall, so no light hangs there.
    /// </summary>
    private static readonly Vector2i[] EastTables = [new(WallRing + 1, 1), new(WallRing + 1, -1)];

    /// <summary>
    ///     A room of floor inside a ring of walls, with doors in its south, north and east walls, in open floor; tables
    ///         outside the east door. Every walkable tile is reachable.
    /// </summary>
    private static (Dictionary<Vector2i, KsRaidTileFlags> Tiles, KsRaidRoom Room, Dictionary<Vector2i, int> Distance) BuildRoom()
    {
        var tiles = new Dictionary<Vector2i, KsRaidTileFlags>();
        var distance = new Dictionary<Vector2i, int>();
        var room = new KsRaidRoom { Bounds = new Box2i(-WallRing + 1, -WallRing + 1, WallRing - 1, WallRing - 1) };
        for (var x = -Extent; x <= Extent; x++)
        {
            for (var y = -Extent; y <= Extent; y++)
            {
                var tile = new Vector2i(x, y);
                var onRing = Math.Max(Math.Abs(x), Math.Abs(y)) == WallRing;
                tiles[tile] = onRing ? KsRaidTileFlags.Wall | KsRaidTileFlags.Blocked : KsRaidTileFlags.Free;
                if (!onRing)
                    distance[tile] = 0;

                if (Math.Max(Math.Abs(x), Math.Abs(y)) < WallRing)
                    room.Tiles.Add(tile);
            }
        }

        foreach (var door in new[] { SouthDoor, NorthDoor, EastDoor })
        {
            tiles[door] = KsRaidTileFlags.Door;
            distance[door] = 0;
        }

        foreach (var table in EastTables)
        {
            tiles[table] = KsRaidTileFlags.Blocked;
            distance.Remove(table);
        }

        return (tiles, room, distance);
    }

    [Test]
    public async Task RoomDoorsGetOneLightPerSideOnAlternatingJambs()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            // Real floor under every light, so each is spawned onto the grid.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -Extent; x <= Extent; x++)
            {
                for (var y = -Extent; y <= Extent; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }
        });

        await Server.WaitAssertion(() =>
        {
            var (tiles, room, distance) = BuildRoom();
            var raidMapUid = SEntMan.Spawn();
            var raidMap = SEntMan.AddComponent<KsRaidMapComponent>(raidMapUid);
            raidMap.Rooms.Add(room);
            foreach (var (tile, steps) in distance)
            {
                raidMap.Distance.Add(tile, steps);
            }

            var doors = KsRaidTileSystem.GetRoomDoors(raidMap, room, tiles);
            Assert.That(doors.Select(door => door.Door), Is.EqualTo(new[] { SouthDoor, NorthDoor, EastDoor }), "precondition: the room's doors, in tile order");

            SEntMan.System<KsRaidHazardLightSystem>().MarkRoomDoors(
                (raidMapUid, raidMap), testMap.Grid, tiles, new HashSet<Vector2i>(), doors, sign: null, light: _light);

            var lights = GetLightTiles(testMap.Grid.Owner);
            // The south door takes the first turn: its north (+y) side's light at its west jamb, its south side's at
            // the east one. The north door takes the next: north side east, south side west. The east door's outside
            // jambs face tables, so only its inside (west) side is lit, at the jamb its turn names (the north one).
            var expected = new[]
            {
                SouthDoor + new Vector2i(-1, 1),
                SouthDoor + new Vector2i(1, -1),
                NorthDoor + new Vector2i(1, 1),
                NorthDoor + new Vector2i(-1, -1),
                EastDoor + new Vector2i(-1, 1),
            };
            Assert.That(lights, Is.EquivalentTo(expected), "one light per lit side of each door, on alternating jambs");
            Assert.That(SComp<KsRaidHazardComponent>(raidMapUid).LightSites, Is.EqualTo(3), "each lit door took one turn of the jamb");
        });
    }

    private List<Vector2i> GetLightTiles(EntityUid gridUid)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var grid = SComp<MapGridComponent>(gridUid);
        var lights = new List<Vector2i>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var metaDataComponent, out var transformComponent))
        {
            if (metaDataComponent.EntityPrototype?.ID == _light.Id && transformComponent.GridUid == gridUid)
                lights.Add(mapSystem.TileIndicesFor(gridUid, grid, transformComponent.Coordinates));
        }

        return lights;
    }
}
