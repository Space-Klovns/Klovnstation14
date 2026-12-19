using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Arrivals;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Arrivals;
using Content.Shared._KS14.CCVar;
using Content.Shared.Buckle.Components;
using Content.Shared.CCVar;
using Content.Shared.Shuttles.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Arrivals;

/// <summary>
///     Arrivals without a terminal: the shuttle idles on a holding map, leaves the moment a latejoiner sits down
///         aboard it, and otherwise behaves as it always did.
/// </summary>
[TestFixture]
[TestOf(typeof(KsArrivalsOnDemandComponent))]
public sealed class KsArrivalsOnDemandTest : GameTest
{
    private const string StationMapId = "KsArrivalsTestStationMap";

    // The test shortens everything it can, and derives its waits from these.
    private const float StartupTime = 0.5f;
    private const float TravelTime = 1f;
    private const float ArrivalTime = 0.5f;
    private const float DockTime = 8f;

    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: [ BaseStation, BaseStationJobsSpawning, BaseStationArrivals ]
  id: KsArrivalsTestStation
  categories: [ HideSpawnMenu ]

- type: gameMap
  id: {StationMapId}
  minPlayers: 0
  mapName: {StationMapId}
  mapPath: /Maps/Test/empty.yml
  stations:
    Station:
      mapNameTemplate: {StationMapId}
      stationProto: KsArrivalsTestStation
      components: []
";

    private TestMapData _stationMap = default!;
    private EntityUid _station;
    private EntityUid _shuttle;
    private EntityUid _holdingMap;

    private async Task SetUpArrivals()
    {
        await OverrideCVar(Side.Server, CCVars.FTLStartupTime, StartupTime);
        await OverrideCVar(Side.Server, CCVars.FTLTravelTime, TravelTime);
        await OverrideCVar(Side.Server, CCVars.FTLArrivalTime, ArrivalTime);
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemand, true);
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemandDockTime, DockTime);

        _stationMap = await Pair.CreateTestMap();

        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CCVars.ArrivalsShuttles, true);

            var stationConfig = SProtoMan.Index<Content.Shared.GameTicking.GameMapPrototype>(StationMapId).Stations["Station"];
            _station = Server.System<StationSystem>().InitializeNewStation(stationConfig, [_stationMap.Grid.Owner], "Test Station");
            _shuttle = SEntMan.GetComponent<StationArrivalsComponent>(_station).Shuttle;
            _holdingMap = SEntMan.GetComponent<KsArrivalsOnDemandComponent>(_shuttle).HoldingMap;
        });
    }

    [TearDown]
    public async Task TurnArrivalsOff()
    {
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.ArrivalsShuttles, false));
    }

    private async Task<EntityUid?> SpawnAsync()
    {
        EntityUid? mobUid = null;
        await Server.WaitPost(() => mobUid = Server.System<StationSpawningSystem>()
            .SpawnPlayerCharacterOnStation(_station, null, null));
        return mobUid;
    }

    private bool IsOnHoldingMap() => SEntMan.GetComponent<TransformComponent>(_shuttle).MapUid == _holdingMap;

    private bool IsAtStation() => SEntMan.GetComponent<TransformComponent>(_shuttle).MapUid == _stationMap.MapUid
                                  && !SEntMan.HasComponent<FTLComponent>(_shuttle);

    /// <summary>
    ///     Runs the game until the condition holds, up to a generous cap.
    /// </summary>
    private async Task RunUntil(System.Func<bool> condition, string what)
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

    [Test]
    public async Task ShuttleIdlesOnAHoldingMapWithNoTerminal()
    {
        await SetUpArrivals();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.AllEntities<ArrivalsSourceComponent>().Count(), Is.Zero, "no terminal is built");
            Assert.That(IsOnHoldingMap(), "the shuttle waits on the holding map");
            Assert.That(SEntMan.HasComponent<FTLComponent>(_shuttle), Is.False, "and isn't going anywhere");
            Assert.That(SEntMan.HasComponent<KsArrivalsHoldingMapComponent>(_holdingMap));
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsOnHoldingMap(), "nobody has spawned, so it stays put");
            Assert.That(SEntMan.HasComponent<FTLComponent>(_shuttle), Is.False);
        });
    }

    [Test]
    public async Task LatejoinerIsSeatedAboardAndTheShuttleLeavesAtOnce()
    {
        await SetUpArrivals();

        var mobUid = await SpawnAsync();
        Assert.That(mobUid, Is.Not.Null, "they spawn");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<PendingClockInComponent>(mobUid!.Value));
            Assert.That(SEntMan.GetComponent<TransformComponent>(mobUid.Value).GridUid, Is.EqualTo(_shuttle),
                "they spawn on the shuttle");
            Assert.That(SEntMan.GetComponent<BuckleComponent>(mobUid.Value).Buckled, "in a seat");
            Assert.That(SEntMan.HasComponent<FTLComponent>(_shuttle), "the shuttle is already off");
        });

        // The shuttle is in hyperspace within a tick or two, as it starts without a warm-up.
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsOnHoldingMap(), Is.False, "left the holding map");
            Assert.That(SEntMan.GetComponent<TransformComponent>(mobUid!.Value).GridUid, Is.EqualTo(_shuttle),
                "with the passenger on it");
        });

        await RunUntil(IsAtStation, "the shuttle to dock at the station");
    }

    [Test]
    public async Task PassengersAreOffloadedAndTheShuttleReturnsToTheHoldingMap()
    {
        await SetUpArrivals();

        var firstUid = (await SpawnAsync())!.Value;
        await RunUntil(IsAtStation, "the shuttle to arrive");

        // Docked with plenty of time left: boarding is still open.
        var latecomerUid = await SpawnAsync();
        Assert.That(latecomerUid, Is.Not.Null);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(latecomerUid!.Value).GridUid, Is.EqualTo(_shuttle),
                "boarding a docked shuttle");
        });

        await RunUntil(() => !IsAtStation() && !IsOnHoldingMap(), "the shuttle to leave");

        // Anyone still aboard is put on the station, and loses the arrivals coupon.
        await RunUntil(IsOnHoldingMap, "the shuttle to return");
        await Server.WaitAssertion(() =>
        {
            foreach (var passenger in new[] { firstUid, latecomerUid!.Value })
            {
                Assert.That(SEntMan.GetComponent<TransformComponent>(passenger).MapUid, Is.EqualTo(_stationMap.MapUid),
                    "left on the station side");
                Assert.That(SEntMan.HasComponent<PendingClockInComponent>(passenger), Is.False);
            }
        });
    }

    [Test]
    public async Task ASecondJoinerWhileInTransitBoardsTheSameShuttle()
    {
        await SetUpArrivals();

        var first = (await SpawnAsync())!.Value;
        var second = (await SpawnAsync())!.Value;

        await Server.WaitAssertion(() =>
        {
            var firstTransform = SEntMan.GetComponent<TransformComponent>(first);
            var secondTransform = SEntMan.GetComponent<TransformComponent>(second);
            Assert.That(secondTransform.GridUid, Is.EqualTo(_shuttle));
            Assert.That(secondTransform.Coordinates, Is.Not.EqualTo(firstTransform.Coordinates), "not on the same seat");
        });
    }

    /// <summary>
    ///     Nobody lands in the cockpit, or on another's seat while there are free ones.
    /// </summary>
    [Test]
    public async Task EveryoneIsSeatedAtAMarkerOnceEach()
    {
        await SetUpArrivals();

        var markers = new List<EntityCoordinates>();
        await Server.WaitPost(() =>
        {
            var query = SEntMan.EntityQueryEnumerator<KsArrivalsSeatMarkerComponent, TransformComponent>();
            while (query.MoveNext(out _, out _, out var transform))
            {
                if (transform.GridUid == _shuttle)
                    markers.Add(transform.Coordinates);
            }
        });

        Assert.That(markers, Is.Not.Empty, "the shuttle's map has seat markers");

        var spawned = new List<EntityUid>();
        for (var i = 0; i < markers.Count; i++)
        {
            spawned.Add((await SpawnAsync())!.Value);
        }

        await Server.WaitAssertion(() =>
        {
            var taken = spawned.Select(uid => SEntMan.GetComponent<TransformComponent>(uid).Coordinates).ToList();
            foreach (var coordinates in taken)
            {
                Assert.That(markers.Any(marker => marker.EntityId == coordinates.EntityId
                                                  && Vector2.Distance(marker.Position, coordinates.Position) < 0.1f),
                    "spawned on a marker");
            }

            Assert.That(taken.Select(coordinates => (coordinates.Position.X, coordinates.Position.Y)).Distinct().Count(),
                Is.EqualTo(markers.Count), "one person to a marker");
        });
    }

    [Test]
    public async Task DestroyedSeatsDontStopAnyoneBoarding()
    {
        await SetUpArrivals();

        await Server.WaitPost(() =>
        {
            var query = SEntMan.AllEntityQueryEnumerator<StrapComponent, TransformComponent>();
            var seats = new List<EntityUid>();
            while (query.MoveNext(out var uid, out _, out var transform))
            {
                if (transform.GridUid == _shuttle)
                    seats.Add(uid);
            }

            Assert.That(seats, Is.Not.Empty, "there were seats to destroy");
            foreach (var seat in seats)
            {
                SEntMan.DeleteEntity(seat);
            }
        });

        var mobUid = await SpawnAsync();
        Assert.That(mobUid, Is.Not.Null);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(mobUid!.Value).GridUid, Is.EqualTo(_shuttle),
                "still aboard, standing at the marker");
            Assert.That(SEntMan.GetComponent<BuckleComponent>(mobUid.Value).Buckled, Is.False);
        });
    }

    [Test]
    public async Task NobodyBoardsAShuttleThatIsLeaving()
    {
        await SetUpArrivals();

        await SpawnAsync();
        await RunUntil(IsAtStation, "the shuttle to arrive");
        await RunUntil(() => !IsAtStation(), "the shuttle to set off home");

        var joinerUid = await SpawnAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(joinerUid is null || SEntMan.GetComponent<TransformComponent>(joinerUid.Value).GridUid != _shuttle,
                "they aren't put aboard a shuttle that is leaving");
        });
    }
}
