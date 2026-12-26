#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server.GameTicking;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Maps;
using Content.Shared.NPC;
using Robust.Shared.EntitySerialization;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A body that reaches over several tiles blocks every one of them in the navmesh, whatever it is
///         (<c>PathfindingSystem.KsReachesOtherTiles</c>), so a vehicle wreck is no gap NPCs path through.
/// </summary>
public sealed class KsNavmeshFootprintTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly EntProtoId TankWreck = "KsCrewVehicleTankWreck";
    private static readonly EntProtoId HumveeWreck = "KsCrewVehicleHumveeWreck";

    private const string Walker = "KsFootprintTestWalker";
    private const string ParkedVehicle = "KsFootprintTestVehicle";

    /// <summary>
    ///     A vehicle thin enough to stand between an NPC and a goal near enough to walk straight at, and long enough to be
    ///         in the way.
    /// </summary>
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobHuman
  id: KsFootprintTestWalker

- type: entity
  id: KsFootprintTestVehicle
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: '-0.15,-1.2,0.15,1.2'
        density: 200
        mask:
        - MobMask
        layer:
        - MidImpassable
  - type: Vehicle
";

    /// <summary>
    ///     A parked vehicle is not anchored, but the navmesh blocks it: an NPC near enough to its goal to walk straight at it
    ///         goes round the vehicle all the same.
    /// </summary>
    [Test]
    public async Task TestNoStraightWalkThroughAParkedVehicle()
    {
        var steeringSystem = SEntMan.System<NPCSteeringSystem>();
        var (gridUid, _) = await SpawnWreck(ParkedVehicle);
        var destination = new EntityCoordinates(gridUid, new Vector2(11.2f, 10.5f));
        EntityUid walkerUid = default;

        await Server.WaitPost(() =>
        {
            walkerUid = SEntMan.SpawnEntity(Walker, new EntityCoordinates(gridUid, new Vector2(9.8f, 10.5f)));
            SEntMan.EnsureComponent<ActiveNPCComponent>(walkerUid);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(steeringSystem.KsIsStraightWalkClear(walkerUid, destination, 1.4f), Is.False);
            steeringSystem.Register(walkerUid, destination).Range = 0.4f;
        });

        var arrived = false;
        for (var i = 0; i < 40 && !arrived; i++)
        {
            await Pair.RunTicksSync(15);
            await Server.WaitPost(() =>
                arrived = (SEntMan.GetComponent<TransformComponent>(walkerUid).LocalPosition - destination.Position).Length() <= 0.6f);
        }

        Assert.That(arrived, "it should have gone round the vehicle");
    }

    /// <summary>
    ///     A vehicle is in the way of neither whoever rides it nor whoever walks up to its rider, who would otherwise stop
    ///         short of them for want of a path into the vehicle's own tiles.
    /// </summary>
    [Test]
    public async Task TestStraightWalkToAndFromARiderIgnoresTheirVehicle()
    {
        var steeringSystem = SEntMan.System<NPCSteeringSystem>();
        var (gridUid, vehicleUid) = await SpawnWreck(ParkedVehicle);

        await Server.WaitAssertion(() =>
        {
            var beside = new EntityCoordinates(gridUid, new Vector2(9.3f, 10.5f));
            var walkerUid = SEntMan.SpawnEntity(Walker, beside);
            var riderUid = SEntMan.SpawnEntity(Walker, new EntityCoordinates(vehicleUid, Vector2.Zero));
            var behindVehicle = new EntityCoordinates(gridUid, new Vector2(11.2f, 10.5f));

            Assert.Multiple(() =>
            {
                Assert.That(steeringSystem.KsIsStraightWalkClear(walkerUid, new EntityCoordinates(riderUid, Vector2.Zero), 2f),
                    "the rider's vehicle should not keep a walker from them");
                Assert.That(steeringSystem.KsIsStraightWalkClear(riderUid, beside, 2f), "nor the rider from anyone else");
                Assert.That(steeringSystem.KsIsStraightWalkClear(walkerUid, behindVehicle, 2f), Is.False,
                    "a ridden vehicle is still in the way of what is behind it");
            });
        });
    }

    /// <summary>
    ///     A parked vehicle that is itself walked to is not in its own way.
    /// </summary>
    [Test]
    public async Task TestClearWalkToAParkedVehicle()
    {
        var (gridUid, vehicleUid) = await SpawnWreck(ParkedVehicle);

        await Server.WaitAssertion(() =>
        {
            var walkerUid = SEntMan.SpawnEntity(Walker, new EntityCoordinates(gridUid, new Vector2(9.3f, 10.5f)));
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, walkerUid);
            blackboard.SetValue("Target", vehicleUid);

            var precondition = new ClearWalkPrecondition { TargetKey = "Target" };
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(precondition, oneOff: true);
            Assert.That(precondition.IsMet(blackboard));
        });
    }

    /// <summary>
    ///     A body moved a long way at once, on the same grid, leaves nothing blocked behind it.
    /// </summary>
    [Test]
    public async Task TestTeleportedBodyLeavesNoBlockedTiles()
    {
        var pathfindingSystem = SEntMan.System<PathfindingSystem>();
        var (gridUid, vehicleUid) = await SpawnWreck(ParkedVehicle);
        var oldTile = new EntityCoordinates(gridUid, new Vector2(10.5f, 10.5f));
        var newTile = new EntityCoordinates(gridUid, new Vector2(2.5f, 2.5f));

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsBlocked(pathfindingSystem, oldTile), "it should block where it stands to begin with");
            SEntMan.System<SharedTransformSystem>().SetCoordinates(vehicleUid, newTile);
        });
        await Pair.RunTicksSync(30);
        await WaitForNavmeshSettled(Pair, gridUid);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(IsBlocked(pathfindingSystem, newTile), "it should block where it is now");
                Assert.That(IsBlocked(pathfindingSystem, oldTile), Is.False, "and no longer where it was");
            });
        });
    }

    /// <summary>
    ///     Entities that count on every tile they cover on a station map, besides loose vehicles, which always did: the
    ///         ones the footprint rule added. Anything not here changed a station's navmesh, so look at it: an
    ///         oversized fixture wants either the rule or a <see cref="KsNavmeshOwnTileOnlyComponent"/>.
    /// </summary>
    private static readonly HashSet<string> StationMapAllowlist =
    [
        "BaseNuclearReactor",
        "FloraTreeChristmas02",
        "GravityGenerator",
        "MachineAnomalyGenerator",
        "ShippingContainerConarex",
        "ShippingContainerDeforest",
        "ShippingContainerNanotrasen",
        "ShippingContainerNanotrasenHeavy",
        "ShippingContainerVitezstvi",
        "ThrusterLarge",
        "Turbine",
        "VehicleTankBodyStatic",
    ];

    /// <summary>
    ///     The tiles a wreck lies over the middle of are blocked, and the tiles beside it are free, for a wreck of each size.
    /// </summary>
    [TestCase("KsCrewVehicleTankWreck")]
    [TestCase("KsCrewVehicleHumveeWreck")]
    public async Task TestWreckBlocksEveryTileItCovers(string wreckPrototype)
    {
        var pathfindingSystem = SEntMan.System<PathfindingSystem>();
        var (gridUid, wreckUid) = await SpawnWreck(wreckPrototype);
        var bounds = new Box2(0, 0, 0, 0);

        await Server.WaitPost(() =>
        {
            // The grid sits at the map's origin, unrotated, so its local space is the map's.
            var transformComponent = SEntMan.GetComponent<TransformComponent>(wreckUid);
            bounds = SEntMan.System<EntityLookupSystem>().GetAABBNoContainer(wreckUid, transformComponent.LocalPosition, transformComponent.LocalRotation);
        });

        var blocked = new List<Vector2i>();
        var free = new List<Vector2i>();
        var open = new List<Vector2i>();

        await Server.WaitPost(() =>
        {
            for (var x = 0; x < 21; x++)
            {
                for (var y = 0; y < 21; y++)
                {
                    var centre = new EntityCoordinates(gridUid, new Vector2(x + 0.5f, y + 0.5f));
                    var tile = new Vector2i(x, y);
                    var tileBox = Box2.FromDimensions(x, y, 1f, 1f);

                    // The middle of the tile is under the wreck: nothing walkable left of it.
                    if (bounds.Contains(tileBox.Center))
                    {
                        if (!IsBlocked(pathfindingSystem, centre))
                            open.Add(tile);
                        else
                            blocked.Add(tile);
                    }
                    // A tile clear of it: still there, so a path can run beside the wreck.
                    else if (!bounds.Enlarged(0.5f).Intersects(tileBox) && Math.Abs(x - 10) <= 3 && Math.Abs(y - 10) <= 3)
                    {
                        if (IsBlocked(pathfindingSystem, centre))
                            blocked.Add(tile);
                        else
                            free.Add(tile);
                    }
                }
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(open, Is.Empty, "tiles with the wreck over their middle should be blocked");
            Assert.That(free, Is.Not.Empty, "the test should look at tiles beside the wreck");
            Assert.That(blocked.Count(tile => !bounds.Contains(new Vector2(tile.X + 0.5f, tile.Y + 0.5f))), Is.Zero,
                "tiles beside the wreck should be free");
            Assert.That(blocked, Has.Count.GreaterThan(1), "the wreck covers more than its centre tile");
        });
    }

    /// <summary>
    ///     A path to a goal straight behind a wreck goes round it: it exists, and no step of it is under the wreck.
    /// </summary>
    [Test]
    public async Task TestPathGoesRoundAWreck()
    {
        var pathfindingSystem = SEntMan.System<PathfindingSystem>();
        var (gridUid, wreckUid) = await SpawnWreck(TankWreck);
        var bounds = new Box2(0, 0, 0, 0);
        System.Threading.Tasks.Task<PathResultEvent> task = default!;

        await Server.WaitPost(() =>
        {
            // The grid sits at the map's origin, unrotated, so its local space is the map's.
            var transformComponent = SEntMan.GetComponent<TransformComponent>(wreckUid);
            bounds = SEntMan.System<EntityLookupSystem>().GetAABBNoContainer(wreckUid, transformComponent.LocalPosition, transformComponent.LocalRotation);
            task = pathfindingSystem.GetPath(new EntityCoordinates(gridUid, new Vector2(10.5f, 1.5f)),
                new EntityCoordinates(gridUid, new Vector2(10.5f, 19.5f)),
                0f,
                PathfindingSystem.PathfindingCollisionLayer,
                PathfindingSystem.PathfindingCollisionMask,
                CancellationToken.None,
                PathFlags.None);
        });

        for (var i = 0; i < 300 && !task.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(task.IsCompletedSuccessfully, "the path request never finished");
        var result = await task;
        Assert.That(result.Result, Is.EqualTo(PathResult.Path));

        var underWreck = result.Path.Where(poly => bounds.Contains(poly.Box.Center)).ToList();
        Assert.That(underWreck, Is.Empty, "the path should go round the wreck, not through it");
        Assert.That(result.Path.Any(poly => poly.Box.Center.X < bounds.Left || poly.Box.Center.X > bounds.Right),
            "the path should leave the column of the wreck");
    }

    /// <summary>
    ///     On every station map, the entities the footprint rule newly makes count on several tiles are the allowlist's:
    ///         the rule changes no station's navmesh anywhere else.
    /// </summary>
    [Test]
    public async Task TestStationMapsOnlyChangeWhereAllowed()
    {
        var prototypeManager = Server.ResolveDependency<IPrototypeManager>();
        var gameTicker = SEntMan.System<GameTicker>();
        var pathfindingSystem = SEntMan.System<PathfindingSystem>();
        var mapSystem = SEntMan.System<Robust.Shared.GameObjects.SharedMapSystem>();
        var found = new Dictionary<string, HashSet<string>>();

        foreach (var mapProto in PostMapInitTest.GameMaps)
        {
            await Server.WaitPost(() =>
            {
                var options = DeserializationOptions.Default with { InitializeMaps = true };
                gameTicker.LoadGameMap(prototypeManager.Index<GameMapPrototype>(mapProto), out var mapId, options);

                var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out var meta, out var xform))
                {
                    if (xform.MapID != mapId || !pathfindingSystem.KsNewlyReachesOtherTiles(uid))
                        continue;

                    var id = meta.EntityPrototype?.ID ?? "(no prototype)";

                    if (!found.TryGetValue(id, out var maps))
                        found[id] = maps = new HashSet<string>();

                    maps.Add(mapProto);
                }

                mapSystem.DeleteMap(mapId);
            });
        }

        var report = string.Join("\n", found.OrderBy(pair => pair.Key).Select(pair => $"    \"{pair.Key}\", // {string.Join(", ", pair.Value.Order())}"));
        TestContext.Out.WriteLine("Entities newly counted on every tile they cover:\n" + report);

        var unexpected = found.Keys.Where(id => !StationMapAllowlist.Contains(id)).Order().ToList();
        Assert.That(unexpected, Is.Empty,
            "these entities now block every navmesh tile they cover on a station map; check each, then allow it or mark it KsNavmeshOwnTileOnlyComponent:\n" + report);
    }

    private static bool IsBlocked(PathfindingSystem pathfindingSystem, EntityCoordinates coordinates)
    {
        var poly = pathfindingSystem.GetPoly(coordinates);
        return poly == null || poly.Data.CollisionLayer != 0 || poly.Data.CollisionMask != 0;
    }

    private async Task<(EntityUid GridUid, EntityUid WreckUid)> SpawnWreck(string prototype)
    {
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        EntityUid wreckUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(0, 0), new Vector2i(20, 20)).Owner;
            wreckUid = SpawnAt(SEntMan, prototype, gridUid, 10, 10);
        });

        await WaitForNavmesh(Pair, gridUid, new Vector2i(0, 0), new Vector2i(0, 0));
        await Pair.RunTicksSync(30);
        await WaitForNavmeshSettled(Pair, gridUid);
        return (gridUid, wreckUid);
    }
}
