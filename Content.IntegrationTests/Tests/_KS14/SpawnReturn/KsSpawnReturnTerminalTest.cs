#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Arrivals;
using Content.Server._KS14.SpawnReturn;
using Content.Server.Shuttles.Components;
using Content.Server.Spawners.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

/// <summary>
///     Returning by arrivals that have a terminal.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSpawnReturnSystem))]
public sealed class KsSpawnReturnTerminalTest : KsSpawnReturnTestBase
{
    private EntityUid? MapOf(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).MapUid;

    private EntityUid TerminalMap() =>
        MapOf(SEntMan.AllEntities<ArrivalsSourceComponent>().First().Owner)!.Value;

    [Test]
    public async Task TheyStartAtTheTerminalsLateJoinPoint()
    {
        await SetUpRound(onDemand: false);

        await Server.WaitAssertion(() =>
        {
            var bodyUid = SpawnAwayBody();
            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));
            Assert.That(MapOf(bodyUid), Is.EqualTo(TerminalMap()), "at the terminal");

            var points = SEntMan.AllEntities<SpawnPointComponent>()
                .Where(point => point.Comp.SpawnType == SpawnPointType.LateJoin && MapOf(point) == TerminalMap())
                .Select(point => SEntMan.GetComponent<TransformComponent>(point).Coordinates);
            Assert.That(points, Does.Contain(SEntMan.GetComponent<TransformComponent>(bodyUid).Coordinates),
                "at a late-join point");
        });
    }

    [Test]
    public async Task OneLeftOnTheShuttleEndsUpOnTheStation()
    {
        await SetUpRound(onDemand: false);

        EntityUid bodyUid = default;
        await Server.WaitAssertion(() =>
        {
            bodyUid = SpawnAwayBody();
            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));

            Assert.That(Server.System<KsArrivalsSeatSystem>().TryPickSeat(ShuttleUid, out var coordinates, out _));
            Server.System<SharedTransformSystem>().SetCoordinates(bodyUid, coordinates);
            Assert.That(GridOf(bodyUid), Is.EqualTo(ShuttleUid), "precondition: aboard");
        });

        await RunUntil(() => MapOf(ShuttleUid) == StationMapUid, "the shuttle to reach the station");
        await RunUntil(() => MapOf(ShuttleUid) != StationMapUid, "the shuttle to leave");
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
            Assert.That(GridOf(bodyUid), Is.EqualTo(StationGridUid), "on the station, not in space"));
    }

    [Test]
    public async Task TheIncapacitatedSkipTheTerminal()
    {
        await SetUpRound(onDemand: false);

        await Server.WaitAssertion(() =>
        {
            var bodyUid = SpawnAwayBody();
            var mobStateSystem = Server.System<MobStateSystem>();
            mobStateSystem.ChangeMobState(bodyUid, MobState.Critical);
            Assert.That(mobStateSystem.IsIncapacitated(bodyUid), "precondition");

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.LateJoinPoint));
            Assert.That(GridOf(bodyUid), Is.EqualTo(StationGridUid));
        });
    }
}
