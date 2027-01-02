#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.SpawnReturn;
using Content.Server._KS14.Speczones;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared.CCVar;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

/// <summary>
///     Returning when arrivals are off.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSpawnReturnSystem))]
public sealed class KsSpawnReturnFallbackTest : KsSpawnReturnTestBase
{
    private const string ObserverPrototype = "KsSpawnReturnTestObserverPoint";

    [TestPrototypes]
    private const string FallbackPrototypes = $@"
- type: entity
  id: {ObserverPrototype}
  components:
  - type: SpawnPoint
    spawn_type: Observer
";

    private async Task SetUpRoundWithoutArrivals()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, CCVars.ArrivalsShuttles, false);
    }

    /// <summary>
    ///     Leaves nothing but what a test puts down itself. Call on the server thread.
    /// </summary>
    private void DeleteSpawnPoints()
    {
        foreach (var point in SEntMan.AllEntities<SpawnPointComponent>().ToList())
        {
            if (point.Comp.SpawnType is SpawnPointType.Observer or SpawnPointType.LateJoin)
                SEntMan.DeleteEntity(point.Owner);
        }
    }

    [Test]
    public async Task WithoutArrivalsTheyGoToALateJoinPoint()
    {
        await SetUpRoundWithoutArrivals();

        await Server.WaitAssertion(() =>
        {
            var bodyUid = SpawnAwayBody();
            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.LateJoinPoint));
            Assert.That(GridOf(bodyUid), Is.EqualTo(StationGridUid));
        });
    }

    [Test]
    public async Task WithoutALateJoinPointTheyGoToTheObserverPoint()
    {
        await SetUpRoundWithoutArrivals();

        await Server.WaitAssertion(() =>
        {
            DeleteSpawnPoints();
            var markerUid = SpawnOnStation(ObserverPrototype, 3);
            var bodyUid = SpawnAwayBody();

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.ObserverPoint));
            var bodyCoordinates = SEntMan.GetComponent<TransformComponent>(bodyUid).Coordinates;
            var markerCoordinates = SEntMan.GetComponent<TransformComponent>(markerUid).Coordinates;
            Assert.That(bodyCoordinates.EntityId, Is.EqualTo(markerCoordinates.EntityId));
            // Picking the point goes through map space and back, which rounds.
            Assert.That(Vector2.Distance(bodyCoordinates.Position, markerCoordinates.Position), Is.LessThan(0.01f),
                "at the marker");
        });
    }

    [Test]
    public async Task TheObserverFallbackNeverPicksASpeczone()
    {
        await SetUpRoundWithoutArrivals();

        await Server.WaitAssertion(() =>
        {
            DeleteSpawnPoints();

            var mapSystem = Server.System<SharedMapSystem>();
            var speczoneMapUid = mapSystem.CreateMap(out var speczoneMapId);
            SEntMan.AddComponent<SpeczoneComponent>(speczoneMapUid);

            // Enough grids that a random one is usually in the speczone.
            for (var i = 0; i < 12; i++)
            {
                var gridEntity = mapSystem.CreateGridEntity(speczoneMapId);
                LayFloor(gridEntity.Owner, 1);
                Server.System<SharedTransformSystem>().SetLocalPosition(gridEntity.Owner, new Vector2(i * 10f, 0f));
            }

            Assert.That(mapSystem.IsPaused(speczoneMapUid), Is.False, "precondition: the speczone is unpaused");

            var bodyUid = SpawnAwayBody();
            var refusals = 0;
            for (var i = 0; i < 40; i++)
            {
                if (!Server.System<KsSpawnReturnSystem>().TryReturn(bodyUid, out _))
                    refusals++;

                Assert.That(SEntMan.GetComponent<TransformComponent>(bodyUid).MapUid, Is.Not.EqualTo(speczoneMapUid),
                    $"put in a speczone, on try {i}");
            }

            Assert.That(refusals, Is.GreaterThan(0), "control: the speczone was never even picked");
        });
    }

    /// <summary>
    ///     A second station, larger than the first, with a late-join point and no arrivals. Call on the server thread.
    /// </summary>
    private (EntityUid StationUid, EntityUid GridUid) AddLargerStation()
    {
        var mapSystem = Server.System<SharedMapSystem>();
        mapSystem.CreateMap(out var mapId);
        var gridUid = mapSystem.CreateGridEntity(mapId).Owner;
        LayFloor(gridUid, 12);

        var stationUid = SEntMan.SpawnEntity(SecondStationPrototype, MapCoordinates.Nullspace);
        Server.System<StationSystem>().AddGridToStation(stationUid, gridUid);

        SEntMan.SpawnEntity(LateJoinPrototype, new EntityCoordinates(gridUid, 7.5f, 0.5f));
        return (stationUid, gridUid);
    }

    private const string SecondStationPrototype = "KsSpawnReturnTestSecondStation";

    [TestPrototypes]
    private const string StationPrototypes = $@"
- type: entity
  parent: [ BaseStation, BaseStationJobsSpawning ]
  id: {SecondStationPrototype}
  categories: [ HideSpawnMenu ]
";

    [Test]
    public async Task AStationWithTheDestinationComesBeforeALargerOne()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, Content.Shared._KS14.CCVar.KsCCVars.ForcedSpawnPriority, "cryosleep");
        var bodyUid = await SpawnPlayerBody();

        await Server.WaitAssertion(() =>
        {
            var (_, largerGridUid) = AddLargerStation();
            var smallerPodUid = SpawnOnStation(PodPrototype, 1);

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep), "only the smaller has a pod");
            Assert.That(IsIn(bodyUid, smallerPodUid));

            Server.System<Robust.Shared.Containers.SharedContainerSystem>().TryRemoveFromContainer(bodyUid, force: true);
            var largerPodUid = SEntMan.SpawnEntity(PodPrototype, new EntityCoordinates(largerGridUid, 1.5f, 0.5f));

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep));
            Assert.That(IsIn(bodyUid, largerPodUid), "both have a pod, so the larger station's");
        });
    }

    [Test]
    public async Task TheStationTheyHoldAJobOnComesFirst()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, Content.Shared._KS14.CCVar.KsCCVars.ForcedSpawnPriority, "cryosleep");
        var bodyUid = await SpawnPlayerBody();

        await Server.WaitAssertion(() =>
        {
            var (_, largerGridUid) = AddLargerStation();
            var smallerPodUid = SpawnOnStation(PodPrototype, 1);
            SEntMan.SpawnEntity(PodPrototype, new EntityCoordinates(largerGridUid, 1.5f, 0.5f));

            var jobsSystem = Server.System<StationJobsSystem>();
            Assert.That(jobsSystem.TryAdjustJobSlot(StationUid, "Passenger", 1, createSlot: true));
            Assert.That(jobsSystem.TryAssignJob(StationUid, "Passenger", ServerSession!.UserId));

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep));
            Assert.That(IsIn(bodyUid, smallerPodUid), "the pod of the station with their job");
        });
    }
}
