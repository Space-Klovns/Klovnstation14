#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.SpawnReturn;
using Content.Server.Preferences.Managers;
using Content.Shared._KS14.CCVar;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Client.UserInterface.Systems.Chat;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

[TestFixture]
[TestOf(typeof(KsSpawnReturnSystem))]
public sealed class KsSpawnReturnCryosleepTest : KsSpawnReturnTestBase
{
    private async Task<(EntityUid BodyUid, EntityUid PodUid)> SetUpPlayerAndPod()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, "cryosleep");

        EntityUid podUid = default;
        await Server.WaitPost(() => podUid = SpawnOnStation(PodPrototype, 1));
        return (await SpawnPlayerBody(), podUid);
    }

    private bool InsertAsUsual(EntityUid bodyUid, EntityUid podUid)
    {
        var containerSystem = Server.System<SharedContainerSystem>();
        var pod = SEntMan.GetComponent<CryostorageComponent>(podUid);
        return containerSystem.Insert(bodyUid, containerSystem.EnsureContainer<ContainerSlot>(podUid, pod.ContainerId));
    }

    [Test]
    public async Task TheSameBodyGoesIntoAPodWithItsBelongings()
    {
        var (bodyUid, podUid) = await SetUpPlayerAndPod();

        EntityUid hatUid = default;
        EntityUid toolUid = default;
        EntityUid mindUid = default;
        await Server.WaitAssertion(() =>
        {
            var inventorySystem = Server.System<InventorySystem>();
            Assert.That(inventorySystem.SpawnItemInSlot(bodyUid, "head", HatPrototype, silent: true, force: true));
            Assert.That(inventorySystem.TryGetSlotEntity(bodyUid, "head", out var wornUid));
            hatUid = wornUid!.Value;

            toolUid = SEntMan.SpawnEntity(ToolPrototype, SEntMan.GetComponent<TransformComponent>(bodyUid).Coordinates);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(bodyUid, toolUid, checkActionBlocker: false));

            Assert.That(Server.System<SharedMindSystem>().TryGetMind(bodyUid, out mindUid, out _));

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep));
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsIn(bodyUid, podUid), "the body itself is in the pod");
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(bodyUid), "still the player's body");
            Assert.That(Server.System<SharedMindSystem>().TryGetMind(bodyUid, out var currentMindUid, out _));
            Assert.That(currentMindUid, Is.EqualTo(mindUid));
            Assert.That(Server.System<InventorySystem>().TryGetSlotEntity(bodyUid, "head", out var wornUid));
            Assert.That(wornUid, Is.EqualTo(hatUid), "still wearing it");
            Assert.That(Server.System<SharedHandsSystem>().IsHolding(bodyUid, toolUid), "still holding it");
        });
    }

    [Test]
    public async Task AReturnerHasNoGracePeriod()
    {
        var (bodyUid, podUid) = await SetUpPlayerAndPod();

        EntityUid controlPodUid = default;
        EntityUid controlUid = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep));
            controlPodUid = SpawnOnStation(PodPrototype, 2);
            controlUid = SpawnAwayBody();
            Assert.That(InsertAsUsual(controlUid, controlPodUid));
        });

        // Long enough for the control, which went in the ordinary way, to be taken away.
        await Pair.RunSeconds(GracePeriodSeconds * 3f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsIn(controlUid, controlPodUid), Is.False, "precondition: the grace period runs out");
            Assert.That(IsIn(bodyUid, podUid), "the returner stays in the pod");
        });
    }

    [Test]
    public async Task AReturnerIsNotToldAboutCryosleep()
    {
        var (bodyUid, podUid) = await SetUpPlayerAndPod();

        var messages = System.Array.Empty<string>();
        await Server.WaitPost(() =>
        {
            var time = ("time", (object)SEntMan.GetComponent<CryostorageComponent>(podUid).GracePeriod.TotalMinutes);
            var localization = Server.ResolveDependency<ILocalizationManager>();
            messages = new[]
            {
                localization.GetString("cryostorage-insert-message-temp", time),
                localization.GetString("cryostorage-insert-message-permanent", time),
            };
        });

        // A reused client still has the chat of the tests before this one.
        var earlier = 0;
        await Client.WaitPost(() => earlier = CountMessages(messages));

        await Server.WaitAssertion(() => Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep)));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
            Assert.That(CountMessages(messages), Is.EqualTo(earlier), "a returner is told about cryosleep"));

        // Control: the same body, put in the ordinary way.
        await Server.WaitPost(() => Server.System<SharedContainerSystem>().TryRemoveFromContainer(bodyUid, force: true));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(InsertAsUsual(bodyUid, podUid)));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(CountMessages(messages), Is.EqualTo(earlier + 1)));
    }

    private int CountMessages(string[] messages)
    {
        return Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History
            .Count(row => messages.Contains(row.Msg.Message));
    }

    [Test]
    public async Task FullPodsArePassedOver()
    {
        var (bodyUid, freePodUid) = await SetUpPlayerAndPod();

        EntityUid fullPodUid = default;
        await Server.WaitAssertion(() =>
        {
            fullPodUid = SpawnOnStation(PodPrototype, 2);
            Assert.That(InsertAsUsual(SpawnAwayBody(), fullPodUid));
        });

        // Pods are tried in a random order, so once would prove little.
        for (var i = 0; i < 12; i++)
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Cryosleep), "the full pod was the only one tried");
                Assert.That(IsIn(bodyUid, freePodUid));
            });

            await Server.WaitPost(() =>
            {
                var containerSystem = Server.System<SharedContainerSystem>();
                containerSystem.TryRemoveFromContainer(bodyUid, force: true);

                // The occupant of the full pod has a short grace period, and is taken away at the end of it.
                if (containerSystem.EnsureContainer<ContainerSlot>(fullPodUid, "storage").ContainedEntity == null)
                    Assert.That(InsertAsUsual(SpawnAwayBody(), fullPodUid));
            });
            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(InsertAsUsual(SpawnAwayBody(), freePodUid), "precondition: fill the last pod");
            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));
            Assert.That(GridOf(bodyUid), Is.EqualTo(ShuttleUid));
        });
    }

    [Test]
    public async Task PodsForAJobOrForRoundStartAreNotUsed()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, "cryosleep");
        await Server.WaitPost(() =>
        {
            SpawnOnStation(JobPodPrototype, 1);
            SpawnOnStation(RoundStartPodPrototype, 2);
        });
        var bodyUid = await SpawnPlayerBody();

        await Server.WaitAssertion(() =>
            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals)));
    }

    [Test]
    public async Task ThoseAPodRefusesGoByShuttle()
    {
        var (bodyUid, podUid) = await SetUpPlayerAndPod();

        await Server.WaitAssertion(() =>
        {
            var mobStateSystem = Server.System<MobStateSystem>();
            mobStateSystem.ChangeMobState(bodyUid, MobState.Critical);
            Assert.That(mobStateSystem.IsIncapacitated(bodyUid), "precondition");

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals), "incapacitated");
            Assert.That(IsIn(bodyUid, podUid), Is.False);

            mobStateSystem.ChangeMobState(bodyUid, MobState.Alive);
            SEntMan.RemoveComponent<CanEnterCryostorageComponent>(bodyUid);

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals), "not one for pods");
            Assert.That(IsIn(bodyUid, podUid), Is.False);
        });
    }

    private async Task SaveSpawnPriority(SpawnPriorityPreference priority)
    {
        var preferencesManager = Server.ResolveDependency<IServerPreferencesManager>();
        var userId = ServerSession!.UserId;

        var profile = (HumanoidCharacterProfile)preferencesManager.GetPreferences(userId).SelectedCharacter;
        await Server.WaitPost(() =>
            preferencesManager.SetProfile(userId, 0, profile.WithSpawnPriorityPreference(priority)).Wait());
    }

    [TestCase(SpawnPriorityPreference.Arrivals, "cryosleep", KsSpawnReturnDestination.Cryosleep)]
    [TestCase(SpawnPriorityPreference.Cryosleep, "arrivals", KsSpawnReturnDestination.Arrivals)]
    public async Task TheForcedPriorityOverridesTheSavedOne(
        SpawnPriorityPreference saved,
        string forced,
        KsSpawnReturnDestination expected)
    {
        await SetUpRound();
        await Server.WaitPost(() => SpawnOnStation(PodPrototype, 1));
        var bodyUid = await SpawnPlayerBody();
        await SaveSpawnPriority(saved);
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, forced);

        await Server.WaitAssertion(() => Assert.That(Return(bodyUid), Is.EqualTo(expected)));
    }

    [Test]
    public async Task ABodyWithNoPlayerGoesByShuttle()
    {
        await SetUpRound();
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, "cryosleep");

        await Server.WaitAssertion(() =>
        {
            var podUid = SpawnOnStation(PodPrototype, 1);
            var bodyUid = SpawnAwayBody();

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));
            Assert.That(IsIn(bodyUid, podUid), Is.False);
        });
    }
}
