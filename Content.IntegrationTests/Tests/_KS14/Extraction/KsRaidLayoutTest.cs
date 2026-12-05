#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction;
using Content.Shared.Atmos.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Content.Shared.Parallax;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using Content.Shared.Tiles;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Raid maps made by real dungeon generation: where players go in and out, how far apart those are, what happens
///         when a dungeon is unplayable, and the map's environment. Mechanism tests, on the test rule and themes;
///         every walking distance is measured here again, independently of the layout system.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLayoutSystem))]
public sealed class KsRaidLayoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.RuleId;
    private readonly EntProtoId _isolatedRule = KsRaidTestPrototypes.Ids.IsolatedRuleId;
    private readonly EntProtoId _beacon = KsRaidTestPrototypes.Ids.BeaconId;
    private readonly ProtoId<KsRaidThemePrototype> _theme = KsRaidTestPrototypes.Ids.ThemeId;
    private readonly ProtoId<KsRaidThemePrototype> _isolatedTheme = KsRaidTestPrototypes.Ids.IsolatedThemeId;

    private readonly ProtoId<KsRaidThemePrototype> _handBuiltTheme = KsRaidTestPrototypes.Ids.HandBuiltThemeId;
    private readonly EntProtoId _mobBlocker = KsRaidTestPrototypes.Ids.MobBlockerId;
    private readonly ProtoId<KsRaidThemePrototype> _zonedTheme = KsRaidTestPrototypes.Ids.ZonedThemeId;

    // The real things whose passability is the subject.
    private static readonly EntProtoId DoorPrototype = "AirlockGlass";
    private static readonly EntProtoId WallPrototype = "WallSolid";
    private static readonly ProtoId<ContentTileDefinition> FloorTile = "FloorSteel";

    // Module data: not static, so the YAML linter does not demand it of public checkouts.
    private readonly EntProtoId _moduleRule = "KsExtractionRule";

    /// <summary>
    ///     Game time a raid may take to generate, every attempt included. Generation is time-sliced, so this is
    ///         generous rather than tuned.
    /// </summary>
    private const float GenerationCapSeconds = 120f;

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [Test]
    public async Task InsertionsAndExtractionsAreMutuallyReachable()
    {
        var theme = SProtoMan.Index(_theme);

        await ForEachRaid(raidMap =>
        {
            Assert.That(raidMap.Comp.InsertionTiles, Has.Count.EqualTo(theme.InsertionCount), "as many insertions as the theme asks for");
            Assert.That(raidMap.Comp.ExtractionTiles, Has.Count.EqualTo(theme.ExtractionCount), "as many extraction tiles as the theme asks for");
            Assert.That(raidMap.Comp.ExtractionPoints, Has.Count.EqualTo(theme.ExtractionCount), "an extraction point on each extraction tile");

            var walked = WalkFrom(raidMap.Owner, new List<Vector2i> { raidMap.Comp.InsertionTiles[0] });

            foreach (var insertion in raidMap.Comp.InsertionTiles)
            {
                Assert.That(walked.ContainsKey(insertion), Is.True, $"insertion {insertion} cannot be walked to from insertion {raidMap.Comp.InsertionTiles[0]}");
            }

            foreach (var beaconUid in raidMap.Comp.ExtractionPoints)
            {
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(beaconUid).EntityPrototype?.ID, Is.EqualTo(_beacon.Id), "the rule's extraction point is what stands there");

                var beaconTile = GetTile(raidMap.Owner, beaconUid);
                Assert.That(raidMap.Comp.ExtractionTiles, Does.Contain(beaconTile), "each extraction point stands on an extraction tile");
                Assert.That(walked.ContainsKey(beaconTile), Is.True, $"extraction point at {beaconTile} cannot be walked to from an insertion");
            }
        });
    }

    [Test]
    public async Task ExtractionsRespectMinDistance()
    {
        var theme = SProtoMan.Index(_theme);

        await ForEachRaid(raidMap =>
        {
            var walked = WalkFrom(raidMap.Owner, raidMap.Comp.InsertionTiles);

            foreach (var beaconUid in raidMap.Comp.ExtractionPoints)
            {
                var beaconTile = GetTile(raidMap.Owner, beaconUid);
                Assert.That(walked.TryGetValue(beaconTile, out var steps), Is.True, $"extraction point at {beaconTile} cannot be walked to");
                Assert.That(steps, Is.GreaterThanOrEqualTo(theme.MinExtractionDistance),
                    $"extraction point at {beaconTile} is {steps} steps from the nearest insertion, the theme asks for at least {theme.MinExtractionDistance}");
            }

            // The distance field everything else reads is the same walk.
            Assert.That(raidMap.Comp.Distance, Has.Count.EqualTo(walked.Count), "the stored distance field covers different tiles from walking it again");
            foreach (var (tile, steps) in walked)
            {
                Assert.That(raidMap.Comp.Distance.GetValueOrDefault(tile, -1), Is.EqualTo(steps), $"the stored distance of {tile} differs from walking it again");
            }
        });
    }

    [Test]
    public async Task IsolatedRoomsRetryThenGiveUp()
    {
        var theme = SProtoMan.Index(_isolatedTheme);
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _isolatedRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Finished, GenerationCapSeconds);
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(probe.MapsSeen, Has.Count.EqualTo(theme.GenerationAttempts), "each attempt should make a map of its own, and no more attempts than the theme allows");
            Assert.That(probe.MostMapsAtOnce, Is.EqualTo(1), "a discarded map should be deleted before the next attempt");
            Assert.That(probe.Records, Is.Empty, "a raid that could not be made should never start");
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "no discarded raid map should be left");
            Assert.That(Server.System<KsRaidGenerationSystem>().RunningJobs, Is.Zero);
        });
    }

    [Test]
    public async Task RaidMapEnvironment()
    {
        var theme = SProtoMan.Index(_theme);
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);

        // Every tick until the raid opens, whatever raid map exists is paused.
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, GenerationCapSeconds);
        var mapsSeenWhileGenerating = 0;
        for (var tick = 0; tick < capTicks && KsRaidTestHelpers.GetPhase(Pair, ruleUid) != KsRaidPhase.Active; tick++)
        {
            await Server.WaitAssertion(() =>
            {
                var query = SEntMan.AllEntityQueryEnumerator<KsRaidMapComponent>();
                while (query.MoveNext(out var mapUid, out _))
                {
                    mapsSeenWhileGenerating++;
                    Assert.That(SEntMan.GetComponent<MetaDataComponent>(mapUid).EntityPaused, Is.True, "a raid map should stay paused until the raid opens");
                }
            });

            await Pair.RunTicksSync(1);
        }

        Assert.That(mapsSeenWhileGenerating, Is.Positive, "the map should have been seen while it was made");
        Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Active), "the raid never opened");

        await Server.WaitAssertion(() =>
        {
            var mapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(mapUid);

            var gridUid = raidMap.GridUid;

            Assert.That(SEntMan.GetComponent<MetaDataComponent>(mapUid).EntityPaused, Is.False, "the open raid's map should run");
            Assert.That(SEntMan.HasComponent<MapGridComponent>(mapUid), Is.False, "the raid map should be a plain map, not a grid");
            Assert.That(SEntMan.GetComponent<TransformComponent>(gridUid).ParentUid, Is.EqualTo(mapUid), "the facility should be a grid on the raid map");
            Assert.That(SEntMan.GetComponent<GravityComponent>(gridUid).Enabled, Is.True, "the facility should have gravity");
            Assert.That(SEntMan.TryGetComponent<GravityComponent>(mapUid, out var mapGravityComponent) && mapGravityComponent.Enabled, Is.False, "the void around it should have none");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(gridUid).BodyType, Is.EqualTo(BodyType.Static), "the facility should be pinned in place");
            Assert.That(SEntMan.HasComponent<GridAtmosphereComponent>(gridUid), Is.False, "the facility should breathe the map's air, with no atmosphere of its own");
            Assert.That(SEntMan.GetComponent<ParallaxComponent>(mapUid).Parallax, Is.EqualTo(theme.Parallax), "the raid map should show the theme's parallax");

            var atmosphereSystem = Server.System<AtmosphereSystem>();
            foreach (var room in raidMap.Rooms)
            {
                var air = atmosphereSystem.GetTileMixture(gridUid, mapUid, room.Tiles[0]);
                Assert.That(atmosphereSystem.IsMixtureProbablySafe(air), Is.True, $"the air in the room at {room.Bounds} should be breathable");
            }

            // The facility's floor can't be taken away: a tile cleared from it comes straight back.
            var mapSystem = Server.System<SharedMapSystem>();
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(gridUid);
            var lockedTile = raidMap.Rooms[0].Tiles[0];
            var tileBefore = mapSystem.GetTileRef(gridUid, gridComponent, lockedTile).Tile;
            mapSystem.SetTile(gridUid, gridComponent, lockedTile, Tile.Empty);
            Assert.That(mapSystem.GetTileRef(gridUid, gridComponent, lockedTile).Tile, Is.EqualTo(tileBefore), "the facility's tiles should be locked");

            // Unlocked and grown, so its mass changes: still no atmosphere of its own.
            Server.System<ProtectedGridSystem>().SetTilesLocked(gridUid, false);
            var outside = new Vector2i((int) MathF.Floor(gridComponent.LocalAABB.Right) + 2, 0);
            for (var y = 0; y < 4; y++)
            {
                mapSystem.SetTile(gridUid, gridComponent, outside + new Vector2i(0, y), tileBefore);
            }
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var gridUid = SEntMan.GetComponent<KsRaidMapComponent>(SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value).GridUid;
            Assert.That(SEntMan.HasComponent<GridAtmosphereComponent>(gridUid), Is.False, "the facility should get no atmosphere of its own when its mass changes");
        });
    }

    /// <summary>
    ///     Content: each raid of the module's rule opens, so its themes make playable raids. A theme that cannot is
    ///         otherwise only an admin alert in game. Waits are skipped through the rule's own test hooks.
    /// </summary>
    [Test]
    public async Task ModuleRuleRaidsOpen()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();
        var raids = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Raids.Count;

        for (var raid = 0; raid < raids; raid++)
        {
            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitPost(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid), $"raid {raid} of {_moduleRule} could not be made");
                KsRaidTestHelpers.SleepNpcs(Pair, rule.RaidMapUid!.Value);
                ruleSystem.ForceEndRaid((ruleUid, rule));
            });

            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raids ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }
    }

    /// <summary>
    ///     On a grid built by hand: rooms A and B joined by an airlock, and a larger room C shut off from both. The
    ///         layout plays A and B (a closed door can be walked through), and nothing of C (what stops a mob shuts
    ///         a room off, whatever its collision layers).
    /// </summary>
    [Test]
    public async Task LayoutKeepsTheRoomsThatCanBeWalkedBetween()
    {
        var theme = SProtoMan.Index(_handBuiltTheme);
        var mapSystem = Server.System<SharedMapSystem>();

        // y 0..2. A: x 0..2. Airlock at (3, 1), walls at (3, 0) and (3, 2). B: x 4..6. Walls at x 7, but for (7, 1),
        // which holds something that stops mobs without being Impassable. C: x 8..12.
        var roomA = Box(0, 2);
        var roomB = Box(4, 6);
        var roomC = Box(8, 12);

        await Server.WaitAssertion(() =>
        {
            var mapUid = mapSystem.CreateMap(out _);
            var (gridUid, grid) = mapSystem.CreateGridEntity(mapUid);
            grid.CanSplit = false; // as generation does: the rooms are laid before what joins them
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()[FloorTile].TileId);

            for (var x = 0; x <= 12; x++)
            {
                for (var y = 0; y <= 2; y++)
                {
                    mapSystem.SetTile(gridUid, grid, new Vector2i(x, y), floor);
                }
            }

            var doorUid = SEntMan.SpawnAtPosition(DoorPrototype, mapSystem.GridTileToLocal(gridUid, grid, new Vector2i(3, 1)));
            var doorPhysicsComponent = SEntMan.GetComponent<PhysicsComponent>(doorUid);
            Assert.That(SEntMan.GetComponent<TransformComponent>(doorUid).Anchored && doorPhysicsComponent.CanCollide && doorPhysicsComponent.Hard
                        && (doorPhysicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0,
                Is.True, $"the closed airlock should be solid, or this test does not test doors (anchored {SEntMan.GetComponent<TransformComponent>(doorUid).Anchored}, collide {doorPhysicsComponent.CanCollide}, hard {doorPhysicsComponent.Hard}, layer {doorPhysicsComponent.CollisionLayer})");
            foreach (var wall in new[] { new Vector2i(3, 0), new Vector2i(3, 2), new Vector2i(7, 0), new Vector2i(7, 2) })
            {
                SEntMan.SpawnAtPosition(WallPrototype, mapSystem.GridTileToLocal(gridUid, grid, wall));
            }

            SEntMan.SpawnAtPosition(_mobBlocker, mapSystem.GridTileToLocal(gridUid, grid, new Vector2i(7, 1)));

            var raidMap = SEntMan.EnsureComponent<KsRaidMapComponent>(mapUid);
            var rooms = new List<DungeonRoom> { ToRoom(roomA), ToRoom(roomB), ToRoom(roomC) };

            var built = Server.System<KsRaidLayoutSystem>().TryBuildLayout((mapUid, raidMap), (gridUid, grid), rooms, theme, new System.Random(1), out var failure);
            Assert.That(built, Is.True, $"the layout failed: {failure}");

            var playedBounds = raidMap.Rooms.ConvertAll(room => room.Bounds);
            Assert.That(playedBounds, Is.EquivalentTo(new[] { ToRoom(roomA).Bounds, ToRoom(roomB).Bounds }),
                "rooms joined by a closed airlock should both be played, and the walled-off room not");

            Assert.That(raidMap.Distance.ContainsKey(new Vector2i(3, 1)), Is.True, "the airlock's tile should be walkable");
            foreach (var tile in roomC)
            {
                Assert.That(raidMap.Distance.ContainsKey(tile), Is.False, $"{tile} of the walled-off room should not be walkable from an insertion");
                Assert.That(raidMap.InsertionTiles, Does.Not.Contain(tile));
                Assert.That(raidMap.ExtractionTiles, Does.Not.Contain(tile));
            }

            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     A row of 3 by 3 rooms that open into each other, laid out by hand: the same theme on a short row and a long
    ///         one puts rooms in every zone, each by its distance as a fraction of the farthest room's, so the zones
    ///         stretch with the map. The short row is far shorter than any fixed zone distance would allow for.
    /// </summary>
    [TestCase(4)]
    [TestCase(30)]
    public async Task ZonesScaleWithTheMap(int roomCount)
    {
        var theme = SProtoMan.Index(_zonedTheme);
        var rooms = new List<HashSet<Vector2i>>();
        for (var room = 0; room < roomCount; room++)
        {
            rooms.Add(Rect(room * 3, 0, room * 3 + 2, 2));
        }

        await LayOutByHand(theme, rooms, new HashSet<Vector2i>(), raidMap =>
        {
            AssertEveryZoneHoldsARoom(theme, raidMap);

            var farthest = 0;
            foreach (var room in raidMap.Rooms)
            {
                farthest = Math.Max(farthest, room.Distance);
            }

            // Rooms open into each other every few steps, so each zone's share of the distance holds rooms of its
            // own and no room needs moving: each is in the zone its fraction of the farthest distance names.
            foreach (var room in raidMap.Rooms)
            {
                var expected = theme.Zones.Count - 1;
                for (var zone = 0; zone < theme.Zones.Count; zone++)
                {
                    if (room.Distance <= theme.Zones[zone].MaxDistanceFraction * farthest)
                    {
                        expected = zone;
                        break;
                    }
                }

                Assert.That(room.Zone, Is.EqualTo(expected),
                    $"the room at {room.Bounds}, {room.Distance} steps out of the farthest room's {farthest}, is in zone {room.Zone}");
            }
        });
    }

    /// <summary>
    ///     Five rooms together and one far down a corridor: by distance alone the middle zone would hold nothing, as
    ///         every room is either near or far. It is given the rooms nearest its edge instead, and nearer rooms
    ///         still never stand in a deeper zone than farther ones.
    /// </summary>
    [Test]
    public async Task EveryZoneHoldsARoomWhenDistancesLeaveAGap()
    {
        var theme = SProtoMan.Index(_zonedTheme);
        var rooms = new List<HashSet<Vector2i>>();
        for (var room = 0; room < 5; room++)
        {
            rooms.Add(Rect(room * 3, 0, room * 3 + 2, 2));
        }

        const int corridorLength = 40;
        var corridor = Rect(15, 1, 15 + corridorLength - 1, 1);
        rooms.Add(Rect(15 + corridorLength, 0, 17 + corridorLength, 2));

        await LayOutByHand(theme, rooms, corridor, raidMap =>
        {
            var distances = raidMap.Rooms.ConvertAll(room => room.Distance);
            distances.Sort();
            var farthest = distances[^1];
            var middleBand = distances.FindAll(distance => distance > theme.Zones[0].MaxDistanceFraction * farthest
                                                           && distance <= theme.Zones[1].MaxDistanceFraction * farthest);
            Assert.That(middleBand, Is.Empty, $"no room should be in the middle of the distances, or this does not test an empty zone (distances {string.Join(" ", distances)})");

            AssertEveryZoneHoldsARoom(theme, raidMap);
        });
    }

    private static void AssertEveryZoneHoldsARoom(KsRaidThemePrototype theme, KsRaidMapComponent raidMap)
    {
        var description = string.Join(", ", raidMap.Rooms.ConvertAll(room => $"{room.Distance} steps: zone {room.Zone}"));
        for (var zone = 0; zone < theme.Zones.Count; zone++)
        {
            Assert.That(raidMap.Rooms.Exists(room => room.Zone == zone), Is.True, $"no room in zone {zone} ({description})");
        }

        Assert.That(raidMap.DeepestZone, Is.EqualTo(theme.Zones.Count - 1));

        foreach (var nearer in raidMap.Rooms)
        {
            foreach (var farther in raidMap.Rooms)
            {
                if (nearer.Distance < farther.Distance)
                    Assert.That(nearer.Zone, Is.LessThanOrEqualTo(farther.Zone), $"a room {nearer.Distance} steps out is in a deeper zone than one {farther.Distance} steps out ({description})");
            }
        }
    }

    /// <summary>
    ///     Floors the rooms and the extra tiles on a new map, lays it out with the theme and calls
    ///         <paramref name="check"/> on the result, then deletes the map.
    /// </summary>
    private async Task LayOutByHand(
        KsRaidThemePrototype theme,
        List<HashSet<Vector2i>> roomTiles,
        HashSet<Vector2i> extraFloor,
        Action<KsRaidMapComponent> check)
    {
        var mapSystem = Server.System<SharedMapSystem>();

        await Server.WaitAssertion(() =>
        {
            var mapUid = mapSystem.CreateMap(out _);
            var (gridUid, grid) = mapSystem.CreateGridEntity(mapUid);
            grid.CanSplit = false; // as generation does: the rooms are laid before what joins them
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()[FloorTile].TileId);

            var rooms = new List<DungeonRoom>();
            foreach (var tiles in roomTiles)
            {
                foreach (var tile in tiles)
                {
                    mapSystem.SetTile(gridUid, grid, tile, floor);
                }

                rooms.Add(ToRoomAnywhere(tiles));
            }

            foreach (var tile in extraFloor)
            {
                mapSystem.SetTile(gridUid, grid, tile, floor);
            }

            var raidMap = SEntMan.EnsureComponent<KsRaidMapComponent>(mapUid);
            var built = Server.System<KsRaidLayoutSystem>().TryBuildLayout((mapUid, raidMap), (gridUid, grid), rooms, theme, new System.Random(1), out var failure);
            Assert.That(built, Is.True, $"the layout failed: {failure}");
            Assert.That(raidMap.Rooms, Has.Count.EqualTo(roomTiles.Count), "every room should be played");

            check(raidMap);

            SEntMan.DeleteEntity(mapUid);
        });
    }

    private static HashSet<Vector2i> Rect(int fromX, int fromY, int toX, int toY)
    {
        var tiles = new HashSet<Vector2i>();
        for (var x = fromX; x <= toX; x++)
        {
            for (var y = fromY; y <= toY; y++)
            {
                tiles.Add(new Vector2i(x, y));
            }
        }

        return tiles;
    }

    private static DungeonRoom ToRoomAnywhere(HashSet<Vector2i> tiles)
    {
        var min = new Vector2i(int.MaxValue, int.MaxValue);
        var max = new Vector2i(int.MinValue, int.MinValue);
        foreach (var tile in tiles)
        {
            min = new Vector2i(Math.Min(min.X, tile.X), Math.Min(min.Y, tile.Y));
            max = new Vector2i(Math.Max(max.X, tile.X), Math.Max(max.Y, tile.Y));
        }

        var bounds = new Box2i(min, max + Vector2i.One);
        return new DungeonRoom(tiles, bounds.Center, bounds, new HashSet<Vector2i>());
    }

    private static HashSet<Vector2i> Box(int fromX, int toX)
    {
        var tiles = new HashSet<Vector2i>();
        for (var x = fromX; x <= toX; x++)
        {
            for (var y = 0; y <= 2; y++)
            {
                tiles.Add(new Vector2i(x, y));
            }
        }

        return tiles;
    }

    private static DungeonRoom ToRoom(HashSet<Vector2i> tiles)
    {
        var minX = int.MaxValue;
        var maxX = int.MinValue;
        foreach (var tile in tiles)
        {
            minX = Math.Min(minX, tile.X);
            maxX = Math.Max(maxX, tile.X);
        }

        var bounds = new Box2i(minX, 0, maxX + 1, 3);
        return new DungeonRoom(tiles, bounds.Center, bounds, new HashSet<Vector2i>());
    }

    /// <summary>
    ///     Runs the test rule and calls <paramref name="check"/> on the map of each of its raids as it opens.
    /// </summary>
    private async Task ForEachRaid(Action<Entity<KsRaidMapComponent>> check)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var raids = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Raids.Count;

        for (var raid = 0; raid < raids; raid++)
        {
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid));

                var mapUid = rule.RaidMapUid!.Value;
                check((mapUid, SEntMan.GetComponent<KsRaidMapComponent>(mapUid)));

                Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
            });

            await Pair.RunTicksSync(1);
        }
    }

    private Vector2i GetTile(EntityUid mapUid, EntityUid uid)
    {
        var gridUid = SEntMan.GetComponent<KsRaidMapComponent>(mapUid).GridUid;
        var grid = SEntMan.GetComponent<MapGridComponent>(gridUid);
        return Server.System<SharedMapSystem>().TileIndicesFor(gridUid, grid, SEntMan.GetComponent<TransformComponent>(uid).Coordinates);
    }

    /// <summary>
    ///     Steps by foot from the nearest source over floor where nothing anchored stops a walking mob, doors and
    ///         climbables excepted.
    /// </summary>
    private Dictionary<Vector2i, int> WalkFrom(EntityUid mapUid, List<Vector2i> sources)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var gridUid = SEntMan.GetComponent<KsRaidMapComponent>(mapUid).GridUid;
        var grid = SEntMan.GetComponent<MapGridComponent>(gridUid);

        bool CanStand(Vector2i tile)
        {
            if (!mapSystem.TryGetTileRef(gridUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                return false;

            var anchored = mapSystem.GetAnchoredEntities(gridUid, grid, tile);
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

        var walked = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();
        foreach (var source in sources)
        {
            Assert.That(CanStand(source), Is.True, $"{source} cannot be stood on");
            if (walked.TryAdd(source, 0))
                queue.Enqueue(source);
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (!walked.ContainsKey(next) && CanStand(next))
                {
                    walked[next] = walked[tile] + 1;
                    queue.Enqueue(next);
                }
            }
        }

        return walked;
    }
}
