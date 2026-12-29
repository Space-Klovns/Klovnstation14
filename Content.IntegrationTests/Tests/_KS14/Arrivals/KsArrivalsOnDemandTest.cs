using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Arrivals;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Arrivals;
using Content.Shared._KS14.CCVar;
using Content.Shared.Buckle.Components;
using Content.Shared.CCVar;
using Content.Shared.Maps;
using Content.Shared.Shuttles.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;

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
    private const float BoardingTime = 12f;
    private const float MaxDockTime = 16f;

    // A real round, as arrivals only take latejoiners while one is running. No player: nobody should spawn at round start.
    public override PoolSettings PoolSettings => new() { Dirty = true, InLobby = true, Connected = false };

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
    Empty:
      mapNameTemplate: {StationMapId}
      stationProto: KsArrivalsTestStation
      components: []
";

    private EntityUid _stationMapUid;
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
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemandBoardingTime, BoardingTime);
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemandMaxDockTime, MaxDockTime);

        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CCVars.ArrivalsShuttles, true);
            Server.CfgMan.SetCVar(CCVars.GameMap, StationMapId);
            Server.System<GameTicker>().StartRound();
        });
        await Pair.RunTicksSync(10);

        await Server.WaitPost(() =>
        {
            _station = SEntMan.AllEntities<StationArrivalsComponent>().Single().Owner;
            _shuttle = SEntMan.GetComponent<StationArrivalsComponent>(_station).Shuttle;
            _holdingMap = SEntMan.GetComponent<KsArrivalsOnDemandComponent>(_shuttle).HoldingMap;

            var stationGrid = Server.System<StationSystem>().GetLargestGrid(_station)!.Value;
            _stationMapUid = SEntMan.GetComponent<TransformComponent>(stationGrid).MapUid!.Value;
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

    private bool IsAtStation() => SEntMan.GetComponent<TransformComponent>(_shuttle).MapUid == _stationMapUid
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
                Assert.That(SEntMan.GetComponent<TransformComponent>(passenger).MapUid, Is.EqualTo(_stationMapUid),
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
            // A seat nudges whoever is buckled to it a little, so match each person to the nearest marker.
            var nearest = new List<int>();
            foreach (var spawnedUid in spawned)
            {
                // Buckling parents someone to their seat, so compare in the world rather than on the grid.
                var transformSystem = SEntMan.System<SharedTransformSystem>();
                var position = transformSystem.GetWorldPosition(spawnedUid);
                var index = markers.FindIndex(marker =>
                    Vector2.Distance(transformSystem.ToMapCoordinates(marker).Position, position) < 0.5f);
                Assert.That(index, Is.GreaterThanOrEqualTo(0), "spawned on a marker");
                nearest.Add(index);
            }

            Assert.That(nearest.Distinct().Count(), Is.EqualTo(markers.Count), "one person to a marker");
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

    private TimeSpan CurTime() => Server.ResolveDependency<IGameTiming>().CurTime;

    private ArrivalsShuttleComponent ArrivalsShuttle() => SEntMan.GetComponent<ArrivalsShuttleComponent>(_shuttle);

    private TimeSpan DockedAt() => SEntMan.GetComponent<KsArrivalsOnDemandComponent>(_shuttle).DockedAt;

    [Test]
    public async Task BoardingADockedShuttleKeepsItDockedLongEnoughToGetOff()
    {
        await SetUpArrivals();

        await SpawnAsync();
        await RunUntil(IsAtStation, "the shuttle to arrive");

        TimeSpan before = default;
        await Server.WaitPost(() => before = ArrivalsShuttle().NextTransfer);

        var mobUid = await SpawnAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(mobUid!.Value).GridUid, Is.EqualTo(_shuttle));

            var remaining = ArrivalsShuttle().NextTransfer - CurTime();
            Assert.That(ArrivalsShuttle().NextTransfer, Is.GreaterThan(before), "the wait was pushed back");
            Assert.That(remaining.TotalSeconds, Is.GreaterThanOrEqualTo(BoardingTime - 0.5),
                "they have the boarding time to get off");
        });
    }

    [Test]
    public async Task BoardingNeverShortensAnAlreadyLongerDockTime()
    {
        // Boarding must only ever extend the wait; one that is already longer is left alone.
        await SetUpArrivals();
        await OverrideCVar(Side.Server, KsCCVars.ArrivalsOnDemandBoardingTime, 1f);

        await SpawnAsync();
        await RunUntil(IsAtStation, "the shuttle to arrive");

        TimeSpan before = default;
        await Server.WaitPost(() => before = ArrivalsShuttle().NextTransfer);

        await SpawnAsync();
        await Server.WaitAssertion(() => Assert.That(ArrivalsShuttle().NextTransfer, Is.EqualTo(before)));
    }

    [Test]
    public async Task LatejoinersCantKeepTheShuttleDockedPastItsCap()
    {
        await SetUpArrivals();

        await SpawnAsync();
        await RunUntil(IsAtStation, "the shuttle to arrive");

        // Late enough that the boarding time reaches past the cap, early enough that the cap still leaves time to get off.
        var boardingCutoff = KsArrivalsBoardingSystem.BoardingCutoff;
        var lateEnough = TimeSpan.FromSeconds(MaxDockTime - BoardingTime) + TimeSpan.FromSeconds(1);
        Assert.That(TimeSpan.FromSeconds(MaxDockTime) - lateEnough, Is.GreaterThan(boardingCutoff), "the test's own timings");
        await RunUntil(() => CurTime() >= DockedAt() + lateEnough, "a while to pass at the dock");
        await SpawnAsync();

        await Server.WaitAssertion(() =>
        {
            Assert.That(ArrivalsShuttle().NextTransfer, Is.EqualTo(DockedAt() + TimeSpan.FromSeconds(MaxDockTime)),
                "the extension stops at the cap");
        });

        // Too close to the cap to be worth boarding.
        await RunUntil(() => CurTime() > DockedAt() + TimeSpan.FromSeconds(MaxDockTime) - boardingCutoff,
            "the cap to get close");
        var lateUid = await SpawnAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(lateUid is null || SEntMan.GetComponent<TransformComponent>(lateUid.Value).GridUid != _shuttle,
                "nobody boards a shuttle that can't be kept for them");
            Assert.That(ArrivalsShuttle().NextTransfer, Is.LessThanOrEqualTo(DockedAt() + TimeSpan.FromSeconds(MaxDockTime)));
        });
    }
}
