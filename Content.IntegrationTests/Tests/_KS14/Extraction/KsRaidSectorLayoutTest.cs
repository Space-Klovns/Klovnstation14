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
using Content.Shared.Procedural.DungeonGenerators;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Raid layouts of sectored maps: ring zones, the sector draw, where insertions may go, how far they walk to the
///         core, and which rooms neighbour which. Real dungeons of the sectored test config
///         (<c>KsTestDungeonSectored</c>, from <c>KsDungeonGenerationTest</c>) laid out with this
///         fixture's themes over seeds, and a hand-built row for a bypass between sectors. Mechanism tests.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLayoutSystem))]
public sealed class KsRaidSectorLayoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly ProtoId<KsRaidThemePrototype> _sectoredTheme = "KsTestRaidThemeSectored";
    private readonly ProtoId<KsRaidThemePrototype> _handBuiltTheme = "KsTestRaidThemeSectoredHandBuilt";

    private static readonly ProtoId<ContentTileDefinition> FloorTile = "FloorSteel";

    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    // Fixed, so a failure is the same failure on every run.
    private static readonly int[] Seeds = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];

    [TestPrototypes]
    private const string Prototypes = @"
# Two sector kinds: a common one, at least one a raid; and one that nobody is put into while the other will take
# them, at most one a raid and drawn often, so most seeds have one.
- type: ksRaidTheme
  id: KsTestRaidThemeSectored
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  zones:
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
  - ring: Outer
    sectorWeight: 5
    maxSectors: 1
    avoidInsertions: true
  - ring: Belt
  - ring: Core

# For the hand-built row, which is too short to walk round anything: no walk ratio.
- type: ksRaidTheme
  id: KsTestRaidThemeSectoredHandBuilt
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
  - ring: Belt
  - ring: Core
";

    /// <summary>
    ///     Over seeds, every layout that is built keeps the sectored map's guarantees; most seeds build. Each check
    ///         is its own method, named for what it proves.
    /// </summary>
    [Test]
    public async Task SectoredLayoutsKeepTheirGuarantees()
    {
        var theme = SProtoMan.Index(_sectoredTheme);
        var built = 0;
        var avoidedKinds = 0;
        var discards = new List<string>();

        foreach (var seed in Seeds)
        {
            await KsRaidTestHelpers.LayOutTheme(Pair, theme, seed, MaxTicksPerDungeon, (layoutBuilt, failure, raidMap, _) =>
            {
                var label = $"{theme.ID} seed {seed}";
                if (!layoutBuilt)
                {
                    discards.Add($"{label}: discarded: {failure}");
                    return;
                }

                built++;
                if (raidMap.Comp.Sectors.Exists(sector => theme.Zones[sector.Zone].AvoidInsertions))
                    avoidedKinds++;

                Assert.Multiple(() =>
                {
                    InsertionsWalkFarToTheCore(theme, raidMap.Comp, label);
                    EverythingIsReachable(raidMap.Comp, label);
                    InsertionsAvoidMarkedSectors(theme, raidMap.Comp, label);
                    ZonesFollowRingsAndSectors(theme, raidMap.Comp, label);
                });
            });
        }

        foreach (var discard in discards)
        {
            TestContext.Out.WriteLine(discard);
        }

        TestContext.Out.WriteLine($"{theme.ID}: {built} of {Seeds.Length} seeds built; {avoidedKinds} had a sector that avoids insertions");

        // Most seeds must build, and enough of them with the avoided kind, or the checks above proved little.
        Assert.That(built, Is.GreaterThanOrEqualTo(Seeds.Length * 2 / 3), "too few seeds gave a layout");
        Assert.That(avoidedKinds, Is.GreaterThanOrEqualTo(2), "too few layouts had a sector that avoids insertions");
    }

    /// <summary>
    ///     Every insertion's walk to the nearest connector's inner door is at least the theme's ratio times its straight
    ///         distance to the core's square.
    /// </summary>
    private static void InsertionsWalkFarToTheCore(KsRaidThemePrototype theme, KsRaidMapComponent raidMap, string label)
    {
        var walk = KsRaidTestHelpers.WalkOver(raidMap, raidMap.Connectors.Select(connector => connector.InnerDoor));
        var coreBounds = raidMap.CoreBounds!.Value;

        foreach (var insertion in raidMap.InsertionTiles)
        {
            var straight = KsRaidTestHelpers.DistanceToBox(insertion, coreBounds);
            Assert.That(walk.TryGetValue(insertion, out var steps), Is.True, $"{label}: insertion {insertion} cannot walk to the core");
            Assert.That(steps, Is.GreaterThanOrEqualTo(theme.MinCoreWalkRatio * straight),
                $"{label}: insertion {insertion} walks {steps} to the core, {straight:0.0} away in a straight line");
        }
    }

    /// <summary>
    ///     From each insertion on its own: every extraction point and a room of the core.
    /// </summary>
    private static void EverythingIsReachable(KsRaidMapComponent raidMap, string label)
    {
        var coreTiles = raidMap.Rooms.Where(room => room.Role == KsRaidRoomRole.Core).SelectMany(room => room.Tiles).ToList();

        foreach (var insertion in raidMap.InsertionTiles)
        {
            var walk = KsRaidTestHelpers.WalkOver(raidMap, [insertion]);

            foreach (var extraction in raidMap.ExtractionTiles)
            {
                Assert.That(walk.ContainsKey(extraction), Is.True, $"{label}: extraction {extraction} cannot be walked to from insertion {insertion}");
            }

            Assert.That(coreTiles.Exists(walk.ContainsKey), Is.True, $"{label}: no core room can be walked to from insertion {insertion}");
        }
    }

    /// <summary>
    ///     Insertions are only in rooms of the outer ring, and never in a sector whose kind avoids them while a sector
    ///         of another kind has rooms.
    /// </summary>
    private static void InsertionsAvoidMarkedSectors(KsRaidThemePrototype theme, KsRaidMapComponent raidMap, string label)
    {
        var otherKindHasRooms = raidMap.Sectors.Exists(sector => !theme.Zones[sector.Zone].AvoidInsertions && sector.Rooms.Count > 0);

        foreach (var insertion in raidMap.InsertionTiles)
        {
            var room = raidMap.Rooms.Find(candidate => candidate.Tiles.Contains(insertion));
            Assert.That(room, Is.Not.Null, $"{label}: insertion {insertion} is in no room");
            Assert.That(room!.Role, Is.EqualTo(KsRaidRoomRole.Outer), $"{label}: insertion {insertion} is in a {room.Role} room");
            Assert.That(room.Ring, Is.EqualTo(KsRaidRing.Outer), $"{label}: insertion {insertion} is in the {room.Ring}");

            if (otherKindHasRooms)
                Assert.That(theme.Zones[room.Zone].AvoidInsertions, Is.False, $"{label}: insertion {insertion} is in a sector that avoids insertions");
        }
    }

    /// <summary>
    ///     Each room's zone is its sector's or its ring's, its ring and sector where it stands; every sector kind is
    ///         drawn within its bounds; connectors and belt gates are in the belt zone; the core's zone is the deepest.
    /// </summary>
    private static void ZonesFollowRingsAndSectors(KsRaidThemePrototype theme, KsRaidMapComponent raidMap, string label)
    {
        var beltZone = theme.Zones.FindIndex(zone => zone.Ring == KsRaidRing.Belt);
        var coreZone = theme.Zones.FindIndex(zone => zone.Ring == KsRaidRing.Core);
        var coreBounds = raidMap.CoreBounds!.Value;
        var beltBounds = raidMap.BeltBounds!.Value;
        var centre = new Vector2i((coreBounds.Left + coreBounds.Right) / 2, (coreBounds.Bottom + coreBounds.Top) / 2);

        Assert.That(raidMap.Sectors, Has.Count.EqualTo(4), $"{label}: sectors");
        Assert.That(raidMap.DeepestZone, Is.EqualTo(coreZone), $"{label}: the deepest zone is not the core's");

        for (var zone = 0; zone < theme.Zones.Count; zone++)
        {
            if (theme.Zones[zone].Ring != KsRaidRing.Outer)
            {
                Assert.That(raidMap.Sectors.Exists(sector => sector.Zone == zone), Is.False, $"{label}: a sector is the non-outer zone {zone}");
                continue;
            }

            var sectors = raidMap.Sectors.Count(sector => sector.Zone == zone);
            Assert.That(sectors, Is.InRange(theme.Zones[zone].MinSectors, theme.Zones[zone].MaxSectors), $"{label}: zone {zone} has {sectors} sectors");
        }

        var gateOfRoom = raidMap.Gates.ToDictionary(gate => gate.Room);
        for (var index = 0; index < raidMap.Rooms.Count; index++)
        {
            var room = raidMap.Rooms[index];
            var where = $"{label}: {room.Role} room {index} at {room.Bounds}";

            switch (room.Role)
            {
                case KsRaidRoomRole.Core:
                    Assert.That(room.Zone, Is.EqualTo(coreZone), where);
                    break;
                case KsRaidRoomRole.Connector:
                    Assert.That(room.Zone, Is.EqualTo(beltZone), where);
                    break;
                case KsRaidRoomRole.Gate:
                    var gate = gateOfRoom[index];
                    if (gate.Wall == KsGateWall.Belt)
                        Assert.That(room.Zone, Is.EqualTo(beltZone), where);
                    else
                        Assert.That(room.Zone, Is.EqualTo(raidMap.Sectors[SectorOf(gate.DoorA, centre)].Zone), where);
                    break;
                default:
                    var tile = room.Tiles[0];
                    if (beltBounds.ContainsTile(tile))
                    {
                        Assert.That(room.Ring, Is.EqualTo(KsRaidRing.Belt), where);
                        Assert.That(room.Zone, Is.EqualTo(beltZone), where);
                    }
                    else
                    {
                        var sector = SectorOf(tile, centre);
                        Assert.That(room.Ring, Is.EqualTo(KsRaidRing.Outer), where);
                        Assert.That(room.Sector, Is.EqualTo(sector), where);
                        Assert.That(room.Zone, Is.EqualTo(raidMap.Sectors[sector].Zone), where);
                        Assert.That(raidMap.Sectors[sector].Rooms, Does.Contain(index), $"{where}: not listed in its sector");
                    }

                    break;
            }
        }
    }

    private static int SectorOf(Vector2i tile, Vector2i centre)
    {
        var east = tile.X >= centre.X;
        var north = tile.Y >= centre.Y;
        return north ? (east ? 0 : 1) : (east ? 3 : 2);
    }

    // The hand-built row, left to right: four 3x3 outer rooms opening into each other, the connector's outer door,
    // the connector, its inner door, two core rooms. The belt holds the connector; the core's square the rest.
    private const int OuterRooms = 4;
    private const int ConnectorRoom = OuterRooms;
    private const int FirstCoreRoom = OuterRooms + 1;
    private const int CoreRoomCount = 2;
    private static readonly Vector2i OuterDoor = new(OuterRooms * 3, 1);
    private static readonly Vector2i InnerDoor = new(OuterRooms * 3 + 4, 1);
    private const int CutOffGateLeft = -6;
    private static readonly ProtoId<KsDungeonConnectorRoomPrototype> CutOffGatePrototype = "KsDungeonConnectorGeneric3x5a";

    /// <summary>
    ///     The row's outer rooms labelled as two sectors with no gate between them: they meet on bare floor, which the
    ///         layout must refuse. Control: labelled as one sector, it lays out.
    /// </summary>
    [Test]
    public async Task HandBuiltBypassFails()
    {
        var theme = SProtoMan.Index(_handBuiltTheme);

        // The first two outer rooms west of the axis, the last two east of it: sectors 2 and 3.
        await LayOutRow(theme, splitBetweenSectors: true, (built, failure, _) =>
        {
            Assert.That(built, Is.False, "two sectors that meet without a gate should fail the layout");
            Assert.That(failure, Does.Contain("other than through a gate"));
        });

        await LayOutRow(theme, splitBetweenSectors: false, (built, failure, raidMap) =>
        {
            Assert.That(built, Is.True, $"the row as one sector should lay out: {failure}");
            Assert.That(raidMap.Sectors[2].Rooms, Has.Count.EqualTo(OuterRooms), "every outer room should be in sector 2");
        });
    }

    /// <summary>
    ///     Insertions on a real layout's tiles: too few preferred tiles are topped up from the sectors that avoid
    ///         insertions, keeping every preferred one; and the walk filter applies to both lists, so preferred tiles that
    ///         all fail it fall back to avoided ones that pass, rather than failing the layout.
    /// </summary>
    [Test]
    public async Task ShortInsertionsAreToppedUpFromAvoidedSectors()
    {
        var theme = SProtoMan.Index(_sectoredTheme);
        var checkedLayouts = 0;

        foreach (var seed in Seeds)
        {
            await KsRaidTestHelpers.LayOutTheme(Pair, theme, seed, MaxTicksPerDungeon, (built, _, raidMap, _) =>
            {
                if (!built || !raidMap.Comp.Sectors.Exists(sector => theme.Zones[sector.Zone].AvoidInsertions))
                    return;

                var label = $"{theme.ID} seed {seed}";
                var tiles = new Dictionary<Vector2i, KsRaidLayoutSystem.KsRaidLayoutTileFlags>();
                foreach (var tile in raidMap.Comp.Distance.Keys)
                {
                    tiles[tile] = KsRaidLayoutSystem.KsRaidLayoutTileFlags.Passable | KsRaidLayoutSystem.KsRaidLayoutTileFlags.MobFree;
                }

                var preferred = new List<Vector2i>();
                var avoided = new List<Vector2i>();
                foreach (var room in raidMap.Comp.Rooms)
                {
                    if (room.Role != KsRaidRoomRole.Outer || room.Ring != KsRaidRing.Outer)
                        continue;

                    (theme.Zones[room.Zone].AvoidInsertions ? avoided : preferred).AddRange(room.Tiles);
                }

                if (preferred.Count == 0 || avoided.Count < theme.InsertionCount)
                    return;

                checkedLayouts++;
                var onePreferred = new List<Vector2i> { preferred[0] };
                var avoidedSet = new HashSet<Vector2i>(avoided);

                // One preferred tile for more insertions: it is kept, the rest come from the avoided sectors.
                var toppedUp = KsRaidLayoutSystem.PickInsertions(tiles, onePreferred, new List<Vector2i>(avoided), farEnough: null, theme.InsertionCount, new System.Random(seed));
                Assert.That(toppedUp, Is.Not.Null, $"{label}: one preferred tile and {avoided.Count} avoided ones gave no insertions");
                Assert.That(toppedUp!, Has.Count.EqualTo(theme.InsertionCount), label);
                Assert.That(toppedUp, Is.Unique, label);
                Assert.That(toppedUp, Does.Contain(preferred[0]), $"{label}: the preferred tile was passed over");
                Assert.That(toppedUp.Count(avoidedSet.Contains), Is.EqualTo(theme.InsertionCount - 1), $"{label}: the rest are not from the avoided sectors");

                // Every preferred tile fails the walk filter: the avoided ones that pass it are used.
                var preferredSet = new HashSet<Vector2i>(preferred);
                Predicate<Vector2i> farEnough = tile => !preferredSet.Contains(tile) && tile.X % 2 == 0;
                var filtered = KsRaidLayoutSystem.PickInsertions(tiles, new List<Vector2i>(preferred), new List<Vector2i>(avoided), farEnough, theme.InsertionCount, new System.Random(seed));
                Assert.That(filtered, Is.Not.Null, $"{label}: preferred tiles that fail the walk filter failed the insertions though avoided ones pass it");
                Assert.That(filtered!, Has.Count.EqualTo(theme.InsertionCount), label);
                foreach (var tile in filtered)
                {
                    Assert.That(avoidedSet.Contains(tile) && farEnough(tile), Is.True, $"{label}: insertion {tile} is not an avoided tile that passes the filter");
                }
            });
        }

        Assert.That(checkedLayouts, Is.GreaterThanOrEqualTo(2), "too few layouts had both kinds of sector, so little was checked");
    }

    /// <summary>
    ///     A gate room cut off from the facility with whatever piece it stands in is left out of the raid, like that
    ///         piece, rather than failing it; one that can be walked to is listed.
    /// </summary>
    [Test]
    public async Task CutOffGateIsLeftOut()
    {
        var theme = SProtoMan.Index(_handBuiltTheme);

        await LayOutRow(theme, splitBetweenSectors: false, (built, failure, raidMap) =>
        {
            Assert.That(built, Is.True, $"a gate in a piece no one can walk to should not fail the layout: {failure}");
            Assert.That(raidMap.Gates, Is.Empty, "a gate no one can walk to should not be listed");
            Assert.That(raidMap.Rooms.Exists(room => room.Role == KsRaidRoomRole.Gate), Is.False, "a gate no one can walk to should not be a room of the raid");
        }, cutOffGate: true);
    }

    /// <summary>
    ///     A theme with ring zones and a map without sectors, or the reverse, fail the layout; every theme's zones are
    ///         sound, and a theme with ring zones builds only from sectored presets, one with distance zones from none.
    /// </summary>
    [Test]
    public async Task ThemesAndPresetsAgreeOnSectors()
    {
        await Server.WaitAssertion(() =>
        {
            foreach (var theme in SProtoMan.EnumeratePrototypes<KsRaidThemePrototype>())
            {
                Assert.That(KsRaidLayoutSystem.GetRingZonesProblem(theme), Is.Null, $"theme {theme.ID}");

                var config = SProtoMan.Index(theme.Dungeon);
                var presets = theme.Presets ?? config.Layers.OfType<PrefabDunGen>().SelectMany(prefab => prefab.Presets).ToList();
                var ringZones = KsRaidLayoutSystem.HasRingZones(theme);

                foreach (var presetId in presets)
                {
                    Assert.That(SProtoMan.Index(presetId).KsSectors, Is.EqualTo(ringZones),
                        $"theme {theme.ID} has {(ringZones ? "ring" : "distance")} zones and preset {presetId} is {(ringZones ? "not " : "")}quartered");
                }

                if (ringZones)
                    Assert.That(config.Layers.OfType<KsSectorDunGen>().Any(), Is.True, $"theme {theme.ID} has ring zones and its config {config.ID} no {nameof(KsSectorDunGen)}");
            }
        });

        // Ring zones on a map with no sectors.
        await LayOutRow(SProtoMan.Index(_handBuiltTheme), splitBetweenSectors: null, (built, failure, _) =>
        {
            Assert.That(built, Is.False, "a theme with ring zones should refuse a map without sectors");
            Assert.That(failure, Does.Contain("disagree on sectors"));
        });
    }

    /// <summary>
    ///     Floors the row, lays it out with the theme, a core and (unless <paramref name="splitBetweenSectors"/> is
    ///         null) sectors, and calls <paramref name="check"/> with the result.
    /// </summary>
    private async Task LayOutRow(KsRaidThemePrototype theme, bool? splitBetweenSectors, Action<bool, string?, KsRaidMapComponent> check, bool cutOffGate = false)
    {
        var mapSystem = Server.System<SharedMapSystem>();

        await Server.WaitAssertion(() =>
        {
            var mapUid = mapSystem.CreateMap(out _);
            var (gridUid, grid) = mapSystem.CreateGridEntity(mapUid);
            grid.CanSplit = false;
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()[FloorTile].TileId);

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
            }

            // West of the row, a floor's width of void apart: a gate room nobody can walk to.
            var cutOffGateRoom = rooms.Count;
            if (cutOffGate)
            {
                rooms.Add(Room(CutOffGateLeft));
                foreach (var tile in rooms[cutOffGateRoom].Tiles)
                {
                    mapSystem.SetTile(gridUid, grid, tile, floor);
                }
            }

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

            core.Connectors.Add(new KsDungeonConnector(ConnectorRoom, default, OuterDoor, InnerDoor, Direction.West, Joined: true));

            KsDungeonSectors? sectors = null;
            if (splitBetweenSectors is { } split)
            {
                sectors = new KsDungeonSectors
                {
                    Core = core.Bounds,
                    Belt = new Box2i(OuterDoor.X + 1, core.Bounds.Bottom - 1, core.Bounds.Right + 1, core.Bounds.Top + 1),
                    // South of the row; split puts the north-south axis between the second and third outer rooms.
                    Centre = split ? new Vector2i(6, 3) : new Vector2i(core.Bounds.Right, 3),
                    Quartered = true,
                };

                if (cutOffGate)
                {
                    var doorA = new Vector2i(CutOffGateLeft - 1, 1);
                    var doorB = new Vector2i(CutOffGateLeft + 3, 1);
                    sectors.Gates.Add(new KsDungeonGate(cutOffGateRoom, CutOffGatePrototype, KsGateWall.Bulkhead, Bulkhead: 1,
                        doorA, doorB, sectors.AreaAt(doorA), sectors.AreaAt(doorB), Joined: true));
                }
            }

            var raidMap = SEntMan.EnsureComponent<KsRaidMapComponent>(mapUid);
            var built = Server.System<KsRaidLayoutSystem>().TryBuildLayout(
                (mapUid, raidMap),
                (gridUid, grid),
                rooms,
                theme,
                new System.Random(1),
                out var failure,
                core: core,
                sectors: sectors);

            check(built, failure, raidMap);

            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     A 3 by 3 room with its left column at <paramref name="left"/>, on the row.
    /// </summary>
    private static DungeonRoom Room(int left)
    {
        var tiles = new HashSet<Vector2i>();
        for (var x = left; x < left + 3; x++)
        {
            for (var y = 0; y <= 2; y++)
            {
                tiles.Add(new Vector2i(x, y));
            }
        }

        var bounds = new Box2i(left, 0, left + 2, 2); // inclusive, as the dungeon's
        return new DungeonRoom(tiles, bounds.Center, bounds, new HashSet<Vector2i>());
    }
}
