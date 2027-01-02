#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.SpawnReturn;
using Content.Shared._KS14.CCVar;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.CCVar;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Storage.EntitySystems;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

/// <summary>
///     Whatever holds a body lets go of it, and it leaves alone.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSpawnReturnSystem))]
public sealed class KsSpawnReturnLetGoTest : KsSpawnReturnTestBase
{
    private const string LockerPrototype = "LockerSteel";
    private const string ChairPrototype = "Chair";
    private const string HolderPrototype = "KsSpawnReturnTestHolder";

    // A mixer that is running refuses to give up what is in it.
    [TestPrototypes]
    private const string LetGoPrototypes = $@"
- type: entity
  id: {HolderPrototype}
  components:
  - type: SolutionContainerMixer
    containerId: holder
    mixing: true
  - type: PowerState
  - type: ContainerContainer
    containers:
      holder: !type:Container
";

    private async Task<(EntityUid BodyUid, EntityUid PodUid)> SetUpPlayerAndPod()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, "cryosleep");

        EntityUid podUid = default;
        await Server.WaitPost(() => podUid = SpawnOnStation(PodPrototype, 1));
        return (await SpawnPlayerBody(), podUid);
    }

    private EntityUid SpawnBeside(EntityUid uid, string prototype)
    {
        return SEntMan.SpawnEntity(prototype, SEntMan.GetComponent<TransformComponent>(uid).Coordinates);
    }

    [Test]
    public async Task ABuckledBodyIsFreed()
    {
        var (bodyUid, podUid) = await SetUpPlayerAndPod();

        await Server.WaitAssertion(() =>
        {
            var chairUid = SpawnBeside(bodyUid, ChairPrototype);
            Assert.That(Server.System<SharedBuckleSystem>().TryBuckle(bodyUid, bodyUid, chairUid, popup: false),
                "precondition");

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep));
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsIn(bodyUid, podUid), "in the pod");
            Assert.That(SEntMan.GetComponent<BuckleComponent>(bodyUid).Buckled, Is.False);
        });
    }

    [Test]
    public async Task ABodyInALockerLeavesIt()
    {
        var (bodyUid, podUid) = await SetUpPlayerAndPod();

        await Server.WaitAssertion(() =>
        {
            var lockerUid = SpawnBeside(bodyUid, LockerPrototype);
            Assert.That(Server.System<SharedEntityStorageSystem>().Insert(bodyUid, lockerUid), "precondition");

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep));
            Assert.That(IsIn(bodyUid, podUid), "in the pod");
        });
    }

    [Test]
    public async Task ABodyIsTakenFromAContainerThatWontGiveItUp()
    {
        var (bodyUid, podUid) = await SetUpPlayerAndPod();

        await Server.WaitAssertion(() =>
        {
            var containerSystem = Server.System<SharedContainerSystem>();
            var holderUid = SpawnBeside(bodyUid, HolderPrototype);
            var container = containerSystem.GetContainer(holderUid, "holder");
            Assert.That(containerSystem.Insert(bodyUid, container), "precondition: inside");
            Assert.That(containerSystem.CanRemove(bodyUid, container), Is.False, "precondition: held");

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep));
            Assert.That(IsIn(bodyUid, podUid), "in the pod");
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task APullEnds(bool bodyIsPulled)
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, CCVars.ArrivalsShuttles, false);

        await Server.WaitAssertion(() =>
        {
            // On the station already: a change of map would end the pull by itself.
            var bodyUid = SpawnOnStation(BodyPrototype, 1);
            var otherUid = SpawnOnStation(BodyPrototype, 2);
            var pullerUid = bodyIsPulled ? otherUid : bodyUid;
            var pulledUid = bodyIsPulled ? bodyUid : otherUid;
            var otherCoordinates = SEntMan.GetComponent<TransformComponent>(otherUid).Coordinates;

            Assert.That(Server.System<PullingSystem>().TryStartPull(pullerUid, pulledUid), "precondition");
            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.LateJoinPoint));

            Assert.That(SEntMan.GetComponent<PullableComponent>(pulledUid).BeingPulled, Is.False, "still pulled");
            Assert.That(SEntMan.GetComponent<PullerComponent>(pullerUid).Pulling, Is.Null, "still pulling");
            Assert.That(SEntMan.GetComponent<TransformComponent>(otherUid).Coordinates, Is.EqualTo(otherCoordinates),
                "the other one stays behind");
        });
    }
}
