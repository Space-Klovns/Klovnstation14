#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.SupplyPod.Passengers;
using Content.Shared.NPC;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.SupplyPod;

/// <summary>
///     A pod sits at its landing zone on the server for the whole fall, so an NPC riding one must not think until the pod
///         lets it out, or it opens fire on whoever stands around the landing zone from inside the pod.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSupplyPodPassengerSystem))]
public sealed class KsSupplyPodPassengerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId CargoPod = "SupplyPodCargoBaseSyndicate";

    private readonly EntProtoId _passenger = "KsTestPodPassenger";
    private readonly EntProtoId _crewedPod = "KsTestCrewedPod";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestPodPassenger
  components:
  - type: MobState
  - type: HTN
    rootTask:
      task: IdleCompound

- type: randomHumanoidSettings
  id: KsTestPodHumanoid
  components:
  - type: HTN
    rootTask:
      task: IdleCompound

- type: entity
  parent: SupplyPodCargoBase
  id: KsTestCrewedPod
  components:
  - type: KsSupplyPodHumanoidPassengers
    settings:
    - KsTestPodHumanoid
    - KsTestPodHumanoid
";

    [Test]
    public async Task PassengerSleepsUntilThePodOpens()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var containerSystem = server.System<SharedContainerSystem>();

        EntityUid podUid = default;
        EntityUid passengerUid = default;

        await server.WaitPost(() =>
        {
            podUid = server.EntMan.SpawnAtPosition(CargoPod, testMap.GridCoords);
            passengerUid = server.EntMan.SpawnAtPosition(_passenger, testMap.GridCoords);
            Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(passengerUid), Is.True,
                "a freshly spawned NPC should be awake, or the test proves nothing about boarding");

            Assert.That(server.System<KsSupplyPodPassengerSystem>().TryBoard(passengerUid, podUid), Is.True);
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(containerSystem.IsEntityInContainer(passengerUid), Is.True, "the pod should not have opened yet");
            Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(passengerUid), Is.False,
                "an NPC inside a falling pod must not think");

            // Healing back up wakes an NPC; inside a pod it must not.
            var mobStateSystem = server.System<MobStateSystem>();
            mobStateSystem.ChangeMobState(passengerUid, MobState.Critical);
            mobStateSystem.ChangeMobState(passengerUid, MobState.Alive);
            Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(passengerUid), Is.False,
                "coming back from critical inside the pod must not wake it");
        });

        // The cargo pod falls, then opens itself a little after landing.
        await RunUntilLetOut(passengerUid);

        await server.WaitAssertion(() =>
        {
            Assert.That(containerSystem.IsEntityInContainer(passengerUid), Is.False, "the pod should have opened by now");
            Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(passengerUid), Is.True,
                "an NPC let out of its pod should be awake");
            Assert.That(server.EntMan.HasComponent<KsSupplyPodPassengerComponent>(passengerUid), Is.False);
        });
    }

    /// <summary>
    ///     A player who has taken control of a passenger keeps it: being let out must not set its AI going under them.
    /// </summary>
    [Test]
    public async Task APassengerUnderAPlayersControlIsNotWoken()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var player = await server.AddDummySession();
        EntityUid passengerUid = default;

        await server.WaitPost(() =>
        {
            var podUid = server.EntMan.SpawnAtPosition(CargoPod, testMap.GridCoords);
            passengerUid = server.EntMan.SpawnAtPosition(_passenger, testMap.GridCoords);
            Assert.That(server.System<KsSupplyPodPassengerSystem>().TryBoard(passengerUid, podUid), Is.True);
            server.PlayerMan.SetAttachedEntity(player, passengerUid);
        });

        await RunUntilLetOut(passengerUid);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<SharedContainerSystem>().IsEntityInContainer(passengerUid), Is.False, "the pod should have opened by now");
            Assert.That(player.AttachedEntity, Is.EqualTo(passengerUid), "precondition: still the player's");
            Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(passengerUid), Is.False,
                "an NPC a player controls must not start thinking for itself when its pod opens");
            Assert.That(server.EntMan.HasComponent<KsSupplyPodPassengerComponent>(passengerUid), Is.False);
        });
    }

    /// <summary>
    ///     A pod that brings its own crew, such as a field support pod's paramilitaries, has them aboard and asleep from
    ///         the moment it exists, and lets them out awake.
    /// </summary>
    [Test]
    public async Task CrewedPodBoardsItsCrewAsleep()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var containerSystem = server.System<SharedContainerSystem>();
        var crew = new System.Collections.Generic.List<EntityUid>();

        await server.WaitPost(() =>
        {
            var podUid = server.EntMan.SpawnAtPosition(_crewedPod, testMap.GridCoords);

            var query = server.EntMan.AllEntityQueryEnumerator<KsSupplyPodPassengerComponent>();
            while (query.MoveNext(out var passengerUid, out var passengerComponent))
            {
                if (passengerComponent.PodUid == podUid)
                    crew.Add(passengerUid);
            }
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(crew, Has.Count.EqualTo(2), "one passenger for each entry");
            foreach (var passengerUid in crew)
            {
                Assert.That(containerSystem.IsEntityInContainer(passengerUid), Is.True, "the crew should ride inside the pod");
                Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(passengerUid), Is.False, "the crew must sleep through the fall");
            }
        });

        foreach (var passengerUid in crew)
            await RunUntilLetOut(passengerUid);

        await server.WaitAssertion(() =>
        {
            foreach (var passengerUid in crew)
            {
                Assert.That(containerSystem.IsEntityInContainer(passengerUid), Is.False, "the pod should have let its crew out");
                Assert.That(server.EntMan.HasComponent<ActiveNPCComponent>(passengerUid), Is.True, "the crew should be awake once out");
            }
        });
    }

    /// <summary>
    ///     Runs until <paramref name="passengerUid"/> is out of its pod, however long the pod takes to fall and open,
    ///         up to a limit no pod comes near.
    /// </summary>
    private async Task RunUntilLetOut(EntityUid passengerUid)
    {
        var containerSystem = Pair.Server.System<SharedContainerSystem>();
        for (var second = 0; second < 60 && containerSystem.IsEntityInContainer(passengerUid); second++)
        {
            await RunSeconds(1f);
        }
    }
}
