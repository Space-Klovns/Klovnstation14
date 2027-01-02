#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Arrivals;
using Content.Server._KS14.SpawnReturn;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared.CCVar;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Shuttles.Components;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

/// <summary>
///     A real round with on-demand arrivals, and a station with a floor and a late-join point to return to.
/// </summary>
public abstract class KsSpawnReturnTestBase : GameTest
{
    private const string StationMapId = "KsSpawnReturnTestStationMap";

    protected const string PodPrototype = "KsSpawnReturnTestPod";
    protected const string JobPodPrototype = "KsSpawnReturnTestJobPod";
    protected const string RoundStartPodPrototype = "KsSpawnReturnTestRoundStartPod";
    protected const string BodyPrototype = "KsSpawnReturnTestBody";
    protected const string HatPrototype = "KsSpawnReturnTestHat";
    protected const string ToolPrototype = "KsSpawnReturnTestTool";
    protected const string LateJoinPrototype = "KsSpawnReturnTestLateJoin";

    protected const float GracePeriodSeconds = 1f;

    // Shortened as far as they go; the waits are derived from what happens, not from these.
    private const float StartupTime = 0.5f;
    private const float TravelTime = 1f;
    private const float ArrivalTime = 0.5f;
    private const float DockTime = 8f;
    protected const float BoardingTime = 12f;
    private const float MaxDockTime = 16f;
    private const float TerminalWaitTime = 5f;

    public override PoolSettings PoolSettings => new() { Dirty = true, InLobby = true, Connected = true };

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: [ BaseStation, BaseStationJobsSpawning, BaseStationArrivals ]
  id: KsSpawnReturnTestStation
  categories: [ HideSpawnMenu ]

- type: gameMap
  id: {StationMapId}
  minPlayers: 0
  mapName: {StationMapId}
  mapPath: /Maps/Test/empty.yml
  stations:
    Empty:
      mapNameTemplate: {StationMapId}
      stationProto: KsSpawnReturnTestStation
      components: []

- type: entity
  parent: CryogenicSleepUnit
  id: {PodPrototype}
  components:
  - type: ContainerSpawnPoint
    containerId: storage
  - type: Cryostorage
    gracePeriod: 1
    noMindGracePeriod: 1

- type: entity
  parent: {PodPrototype}
  id: {JobPodPrototype}
  components:
  - type: ContainerSpawnPoint
    containerId: storage
    job: Passenger

- type: entity
  parent: {PodPrototype}
  id: {RoundStartPodPrototype}
  components:
  - type: ContainerSpawnPoint
    containerId: storage
    spawnType: Job

- type: entity
  id: {LateJoinPrototype}
  components:
  - type: SpawnPoint
    spawn_type: LateJoin

# The test station has no air.
- type: entity
  parent: MobHuman
  id: {BodyPrototype}
  components:
  - type: Godmode

- type: entity
  parent: BaseItem
  id: {HatPrototype}
  components:
  - type: Clothing
    slots: [ HEAD ]

- type: entity
  parent: BaseItem
  id: {ToolPrototype}
";

    protected EntityUid StationUid;
    protected EntityUid StationGridUid;
    protected EntityUid StationMapUid;
    protected EntityUid ShuttleUid;
    private EntityUid _awayGridUid;

    /// <param name="onDemand">False for arrivals with a terminal.</param>
    protected async Task SetUpRound(bool onDemand = true)
    {
        await OverrideCVar(Side.Server, CCVars.FTLStartupTime, StartupTime);
        await OverrideCVar(Side.Server, CCVars.FTLTravelTime, TravelTime);
        await OverrideCVar(Side.Server, CCVars.FTLArrivalTime, ArrivalTime);
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemand, onDemand);
        await OverrideCVar(Side.Server, CCVars.ArrivalsCooldown, TerminalWaitTime);
        await OverrideCVar(Side.Server, CCVars.ArrivalsPlanet, false);
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemandDockTime, DockTime);
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemandBoardingTime, BoardingTime);
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemandMaxDockTime, MaxDockTime);

        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CCVars.ArrivalsShuttles, true);
            Server.CfgMan.SetCVar(CCVars.GameMap, StationMapId);
            Server.System<GameTicker>().StartRound();
        });
        await Pair.RunTicksSync(10);

        // Made after the round starts, which would throw it away.
        var testMap = await Pair.CreateTestMap();
        _awayGridUid = testMap.Grid;

        await Server.WaitPost(() =>
        {
            StationUid = SEntMan.AllEntities<StationArrivalsComponent>().Single().Owner;
            ShuttleUid = SEntMan.GetComponent<StationArrivalsComponent>(StationUid).Shuttle;
            StationGridUid = Server.System<StationSystem>().GetLargestGrid(StationUid)!.Value;
            StationMapUid = SEntMan.GetComponent<TransformComponent>(StationGridUid).MapUid!.Value;

            // The empty map has a single tile.
            LayFloor(StationGridUid, 8);

            SpawnOnStation(LateJoinPrototype, 7);
        });
    }

    [TearDown]
    public async Task TurnArrivalsOff()
    {
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.ArrivalsShuttles, false));
    }

    /// <summary>
    ///     Call on the server thread.
    /// </summary>
    protected EntityUid SpawnOnStation(string prototype, int column)
    {
        return SEntMan.SpawnEntity(prototype, new EntityCoordinates(StationGridUid, column + 0.5f, 0.5f));
    }

    /// <summary>
    ///     Lays a square of floor from the grid's origin. Call on the server thread.
    /// </summary>
    protected void LayFloor(EntityUid gridUid, int side)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var grid = SEntMan.GetComponent<MapGridComponent>(gridUid);
        var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["FloorSteel"].TileId);
        for (var x = 0; x < side; x++)
        {
            for (var y = 0; y < side; y++)
            {
                mapSystem.SetTile(gridUid, grid, new Vector2i(x, y), floor);
            }
        }
    }

    /// <summary>
    ///     A body somewhere that isn't the station. Call on the server thread.
    /// </summary>
    protected EntityUid SpawnAwayBody()
    {
        return SEntMan.SpawnEntity(BodyPrototype, new EntityCoordinates(_awayGridUid, 0.5f, 0.5f));
    }

    /// <summary>
    ///     A body somewhere away, with the connected player in it.
    /// </summary>
    protected async Task<EntityUid> SpawnPlayerBody()
    {
        EntityUid bodyUid = default;
        await Server.WaitPost(() =>
        {
            Server.System<GameTicker>().PlayerJoinGame(ServerSession!, silent: true);
            bodyUid = SpawnAwayBody();
            var mindSystem = Server.System<SharedMindSystem>();
            var mind = mindSystem.CreateMind(ServerSession!.UserId);
            mindSystem.TransferTo(mind, bodyUid);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() => Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(bodyUid), "precondition"));
        return bodyUid;
    }

    /// <summary>
    ///     Returns the body and says where it went. Call on the server thread.
    /// </summary>
    protected KsSpawnReturnDestination Return(EntityUid bodyUid)
    {
        Assert.That(Server.System<KsSpawnReturnSystem>().TryReturn(bodyUid, out var destination), "it can be returned");
        return destination;
    }

    protected bool IsIn(EntityUid bodyUid, EntityUid containerOwnerUid)
    {
        return Server.System<SharedContainerSystem>().TryGetContainingContainer((bodyUid, null), out var container) &&
               container.Owner == containerOwnerUid;
    }

    protected EntityUid? GridOf(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).GridUid;

    protected bool IsShuttleOnHoldingMap() => SEntMan.GetComponent<TransformComponent>(ShuttleUid).MapUid ==
                                              SEntMan.GetComponent<KsArrivalsOnDemandComponent>(ShuttleUid).HoldingMap;

    protected bool IsShuttleAtStation() => SEntMan.GetComponent<TransformComponent>(ShuttleUid).MapUid == StationMapUid &&
                                           !SEntMan.HasComponent<FTLComponent>(ShuttleUid);

    /// <summary>
    ///     Runs the game until the condition holds, up to a generous cap.
    /// </summary>
    protected async Task RunUntil(Func<bool> condition, string what)
    {
        var ticksPerSecond = (int)Server.CfgMan.GetCVar(Robust.Shared.CVars.NetTickrate);
        for (var i = 0; i < ticksPerSecond * 60; i++)
        {
            var reached = false;
            await Server.WaitPost(() => reached = condition());
            if (reached)
                return;

            await Pair.RunTicksSync(1);
        }

        Assert.Fail($"Gave up waiting for {what}.");
    }
}
