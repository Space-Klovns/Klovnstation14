#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Raid layouts of maps with a structural core, on grids built by hand: a row of 3 by 3 rooms that open into each
///         other, four outer rooms, then a connector room between its two doors, then two core rooms. Where the core
///         is and what is its connector is handed to the layout as the dungeon would. Mechanism tests on the test
///         themes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLayoutSystem))]
public sealed class KsRaidCoreLayoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly ProtoId<KsRaidThemePrototype> _coredTheme = KsRaidTestPrototypes.Ids.CoredThemeId;

    private static readonly ProtoId<ContentTileDefinition> FloorTile = "FloorSteel";

    private const int OuterRooms = 4;

    // Room indices in the hand-built dungeon: the outer rooms first, then the connector, then the core.
    private const int ConnectorRoom = OuterRooms;
    private const int FirstCoreRoom = OuterRooms + 1;
    private const int CoreRoomCount = 2;

    private static readonly Vector2i OuterDoor = new(OuterRooms * 3, 1);
    private static readonly Vector2i InnerDoor = new(OuterRooms * 3 + 4, 1);

    // A second connector, below the first outer room: its outer door opens onto that room, its inner door onto nothing.
    private const int DeadEndConnectorRoom = FirstCoreRoom + CoreRoomCount;
    private static readonly Vector2i DeadEndOuterDoor = new(1, -1);
    private static readonly Vector2i DeadEndInnerDoor = new(1, -5);

    [Test]
    public async Task CoreRoomsAreTheDeepestZone()
    {
        var theme = SProtoMan.Index(_coredTheme);

        await LayOut(theme, core: MakeCore(joined: true), bypass: false, (built, failure, raidMap) =>
        {
            Assert.That(built, Is.True, $"the layout failed: {failure}");

            var deepest = theme.Zones.Count - 1;
            Assert.That(raidMap.DeepestZone, Is.EqualTo(deepest));

            foreach (var room in raidMap.Rooms)
            {
                if (room.Role == KsRaidRoomRole.Core)
                    Assert.That(room.Zone, Is.EqualTo(deepest), $"core room at {room.Bounds} is in zone {room.Zone}");
                else
                    Assert.That(room.Zone, Is.LessThan(deepest), $"{room.Role} room at {room.Bounds} is in the core's zone");
            }

            Assert.That(raidMap.Rooms.Count(room => room.Role == KsRaidRoomRole.Core), Is.EqualTo(CoreRoomCount));
            Assert.That(raidMap.GeneratorRoom, Is.Not.Null, "the generator room should be recorded");
            Assert.That(raidMap.Rooms[raidMap.GeneratorRoom!.Value].IsGenerator, Is.True);
            Assert.That(raidMap.Rooms[raidMap.GeneratorRoom.Value].Role, Is.EqualTo(KsRaidRoomRole.Core));
        });
    }

    [Test]
    public async Task ConnectorsAreTheZoneBefore()
    {
        var theme = SProtoMan.Index(_coredTheme);
        var core = MakeCore(joined: true);

        await LayOut(theme, core, bypass: false, (built, failure, raidMap) =>
        {
            Assert.That(built, Is.True, $"the layout failed: {failure}");

            var connectors = raidMap.Rooms.FindAll(room => room.Role == KsRaidRoomRole.Connector);
            Assert.That(connectors, Has.Count.EqualTo(1));
            Assert.That(connectors[0].Zone, Is.EqualTo(theme.Zones.Count - 2), "the connector should be in the zone before the core's");

            Assert.That(raidMap.Connectors, Has.Count.EqualTo(1));
            Assert.That(raidMap.Rooms[raidMap.Connectors[0].Room].Role, Is.EqualTo(KsRaidRoomRole.Connector));
            Assert.That(raidMap.Connectors[0].OuterDoor, Is.EqualTo(OuterDoor));
            Assert.That(raidMap.Connectors[0].InnerDoor, Is.EqualTo(InnerDoor));
            Assert.That(raidMap.CoreBounds, Is.EqualTo(core.Bounds));
        });
    }

    [Test]
    public async Task InsertionsAreNeverInTheCore()
    {
        var theme = SProtoMan.Index(_coredTheme);

        // Insertions are spread out, so a second one would go to the far end of the row, in the core, if it could.
        Assert.That(theme.InsertionCount, Is.AtLeast(2), "the test theme must ask for several insertions");
        Assert.That(theme.AllowCoreExtraction, Is.False, "the test theme must keep extraction points out of the core");

        await LayOut(theme, MakeCore(joined: true), bypass: false, (built, failure, raidMap) =>
        {
            Assert.That(built, Is.True, $"the layout failed: {failure}");

            var inside = raidMap.Rooms
                .Where(room => room.Role != KsRaidRoomRole.Outer)
                .SelectMany(room => room.Tiles)
                .ToHashSet();

            foreach (var tile in raidMap.InsertionTiles)
            {
                Assert.That(inside, Does.Not.Contain(tile), $"insertion {tile} is in the core or a connector");
            }

            foreach (var tile in raidMap.ExtractionTiles)
            {
                Assert.That(inside, Does.Not.Contain(tile), $"extraction {tile} is in the core or a connector");
            }
        });
    }

    /// <summary>
    ///     A strip of floor alongside the row leads from the outer rooms straight into the core, past the connector:
    ///         the map is no good.
    /// </summary>
    [Test]
    public async Task BypassedCoreFailsTheLayout()
    {
        var theme = SProtoMan.Index(_coredTheme);

        await LayOut(theme, MakeCore(joined: true), bypass: true, (built, failure, _) =>
        {
            Assert.That(built, Is.False, "a core that can be walked into around its connector should fail the layout");
            Assert.That(failure, Does.Contain("around the connectors"));
        });
    }

    [Test]
    public async Task UnjoinedConnectorsFailTheLayout()
    {
        var theme = SProtoMan.Index(_coredTheme);

        await LayOut(theme, MakeCore(joined: false), bypass: false, (built, failure, _) =>
        {
            Assert.That(built, Is.False, "a core whose only connector no corridor reached should fail the layout");
            Assert.That(failure, Does.Contain($"connector room {ConnectorRoom} "));
        });
    }

    /// <summary>
    ///     Seen in a raid: the core was entered through one connector, and the other, which no corridor reached on the
    ///         inside, was left as a dead end with a walled door. Every connector must join both sides.
    /// </summary>
    [Test]
    public async Task AnUnjoinedConnectorBesideAJoinedOneFailsTheLayout()
    {
        var theme = SProtoMan.Index(_coredTheme);
        var core = MakeCore(joined: true);
        core.Connectors.Add(new KsDungeonConnector(DeadEndConnectorRoom, default, DeadEndOuterDoor, DeadEndInnerDoor, Direction.South, Joined: false));

        await LayOut(theme, core, bypass: false, (built, failure, raidMap) =>
        {
            Assert.That(built, Is.False,
                $"a core with a connector no corridor reached inside should fail the layout, not keep it as a dead end ({raidMap.Connectors.Count} connectors kept)");
            Assert.That(failure, Does.Contain($"connector room {DeadEndConnectorRoom} "));
        }, deadEndRoom: true);
    }

    /// <summary>
    ///     Fewer connectors join the core than its layer asks for: the map is no good.
    /// </summary>
    [Test]
    public async Task FewerConnectorsThanTheLayerAsksForFailTheLayout()
    {
        var theme = SProtoMan.Index(_coredTheme);
        var core = MakeCore(joined: true);
        core.MinConnectors = core.Connectors.Count + 1;

        await LayOut(theme, core, bypass: false, (built, failure, _) =>
        {
            Assert.That(built, Is.False, "a core with fewer connectors than its layer's minimum should fail the layout");
            Assert.That(failure, Does.Contain($"at least {core.MinConnectors}"));
        });
    }

    [Test]
    public async Task MissingCoreFailsWhenRequired()
    {
        var theme = SProtoMan.Index(_coredTheme);
        Assert.That(theme.RequireCore, Is.True, "the test theme must require a core");

        await LayOut(theme, core: null, bypass: false, (built, failure, _) =>
        {
            Assert.That(built, Is.False, "a theme that requires a core should refuse a map without one");
            Assert.That(failure, Does.Contain("structural core"));
        });
    }

    /// <summary>
    ///     The core as the dungeon would record it for the hand-built row: the two last rooms, the connector before
    ///         them, the first core room in the generator slot.
    /// </summary>
    private static KsDungeonCore MakeCore(bool joined)
    {
        var core = new KsDungeonCore
        {
            Bounds = new Box2i(InnerDoor.X, -4, InnerDoor.X + 14, 10),
            GeneratorRoom = FirstCoreRoom,
            MinConnectors = 1,
        };

        for (var i = 0; i < CoreRoomCount; i++)
        {
            core.CoreRooms.Add(FirstCoreRoom + i);
        }

        core.Connectors.Add(new KsDungeonConnector(ConnectorRoom, default, OuterDoor, InnerDoor, Direction.West, joined));
        return core;
    }

    /// <summary>
    ///     Floors the row (and with <paramref name="bypass"/> a strip along it from the first outer room to the last
    ///         core room; with <paramref name="deadEndRoom"/> a room below the first outer room, opening onto it), lays
    ///         it out with the theme and the core, and calls <paramref name="check"/> with the result.
    /// </summary>
    private async Task LayOut(
        KsRaidThemePrototype theme,
        KsDungeonCore? core,
        bool bypass,
        Action<bool, string?, KsRaidMapComponent> check,
        bool deadEndRoom = false)
    {
        var mapSystem = Server.System<SharedMapSystem>();

        await Server.WaitAssertion(() =>
        {
            var mapUid = mapSystem.CreateMap(out _);
            var (gridUid, grid) = mapSystem.CreateGridEntity(mapUid);
            grid.CanSplit = false; // as generation does: the rooms are laid before what joins them
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()[FloorTile].TileId);

            // Outer rooms, then the outer door, the connector, the inner door, then the core rooms.
            var rooms = new List<DungeonRoom>();
            var x = 0;
            for (var i = 0; i < OuterRooms; i++, x += 3)
            {
                rooms.Add(Room(x));
            }

            x++; // the outer door
            rooms.Add(Room(x));
            x += 4; // the connector, then the inner door
            for (var i = 0; i < CoreRoomCount; i++, x += 3)
            {
                rooms.Add(Room(x));
            }

            for (var tileX = 0; tileX < x; tileX++)
            {
                for (var y = 0; y <= 2; y++)
                {
                    mapSystem.SetTile(gridUid, grid, new Vector2i(tileX, y), floor);
                }

                if (bypass)
                    mapSystem.SetTile(gridUid, grid, new Vector2i(tileX, 3), floor);
            }

            if (deadEndRoom)
            {
                var deadEnd = Room(0, bottom: DeadEndInnerDoor.Y + 1);
                rooms.Add(deadEnd);
                mapSystem.SetTile(gridUid, grid, DeadEndOuterDoor, floor);
                foreach (var tile in deadEnd.Tiles)
                {
                    mapSystem.SetTile(gridUid, grid, tile, floor);
                }
            }

            var raidMap = SEntMan.EnsureComponent<KsRaidMapComponent>(mapUid);
            var built = Server.System<KsRaidLayoutSystem>().TryBuildLayout((mapUid, raidMap), (gridUid, grid), rooms, theme, new System.Random(1), out var failure, core: core);

            check(built, failure, raidMap);

            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     A 3 by 3 room with its left column at <paramref name="left"/> and its bottom row at <paramref name="bottom"/>,
    ///         on the row unless told otherwise.
    /// </summary>
    private static DungeonRoom Room(int left, int bottom = 0)
    {
        var tiles = new HashSet<Vector2i>();
        for (var x = left; x < left + 3; x++)
        {
            for (var y = bottom; y <= bottom + 2; y++)
            {
                tiles.Add(new Vector2i(x, y));
            }
        }

        var bounds = new Box2i(left, bottom, left + 2, bottom + 2); // inclusive, as the dungeon's
        return new DungeonRoom(tiles, bounds.Center, bounds, new HashSet<Vector2i>());
    }
}
