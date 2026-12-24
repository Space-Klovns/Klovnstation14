#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.SupplyPod;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.SupplyPod;

/// <summary>
///     <see cref="SupplyPodSystem.TryLaunchPod"/> with <c>departs</c>: a grounded pod sent away for good is deleted at the
///         top of its climb; one launched without it turns round and comes back down.
/// </summary>
[TestFixture]
[TestOf(typeof(SupplyPodSystem))]
public sealed class KsSupplyPodDepartTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    // An id that exists only in the test prototypes below.
    private readonly EntProtoId _pod = "KsTestDepartPod";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestDepartPod
  components:
  - type: SupplyPod
    launchDuration: 1s
    fallDuration: 30s
";

    [Test]
    public async Task ADepartingPodIsGoneAtTheTopOfItsClimbAndAnotherComesBack()
    {
        var testMap = await Pair.CreateTestMap();
        var supplyPodSystem = Server.System<SupplyPodSystem>();

        EntityUid departingUid = default, returningUid = default;
        await Server.WaitPost(() =>
        {
            departingUid = supplyPodSystem.SpawnUnlaunchedPod(_pod, testMap.GridCoords);
            returningUid = supplyPodSystem.SpawnUnlaunchedPod(_pod, testMap.GridCoords);
            Assert.That(supplyPodSystem.TryLaunchPod(departingUid, departs: true), Is.True);
            Assert.That(supplyPodSystem.TryLaunchPod(returningUid), Is.True);
        });

        var launchSeconds = (float) SEntMan.GetComponent<SupplyPodComponent>(departingUid).LaunchDuration.TotalSeconds;
        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) ((launchSeconds + 1f) * tickRate));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(departingUid), Is.True, "a departing pod should be gone at the top of its climb");
            Assert.That(SEntMan.EntityExists(returningUid), Is.True, "control: a pod launched to come back should still exist");
            Assert.That(SEntMan.GetComponent<ActiveSupplyPodComponent>(returningUid).Ascending, Is.False, "control: it should be on its way back down");
        });
    }

    /// <summary>
    ///     A pod with no fall sound left to play, whether on its way up or already heard falling, sits out a paused map
    ///         and carries on.
    /// </summary>
    [Test]
    public async Task APodWithNoFallSoundToComeSurvivesItsMapPausing()
    {
        var testMap = await Pair.CreateTestMap();
        var supplyPodSystem = Server.System<SupplyPodSystem>();
        var mapSystem = Server.System<SharedMapSystem>();

        EntityUid risingUid = default, fallingUid = default;
        await Server.WaitPost(() =>
        {
            risingUid = supplyPodSystem.SpawnUnlaunchedPod(_pod, testMap.GridCoords);
            Assert.That(supplyPodSystem.TryLaunchPod(risingUid), Is.True);
            fallingUid = SEntMan.SpawnEntity(_pod, testMap.GridCoords);
        });

        // Its sound has no delay, so this plays it.
        await Pair.RunTicksSync(3);
        await Server.WaitPost(() => mapSystem.SetPaused(testMap.MapId, true));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<ActiveSupplyPodComponent>(risingUid).Ascending, Is.True, "precondition: still on its way up");
            var landsAt = SEntMan.GetComponent<ActiveSupplyPodComponent>(fallingUid).LaunchFinishTime;

            Assert.That(() => mapSystem.SetPaused(testMap.MapId, false), Throws.Nothing, "unpausing a map with supply pods in flight should not throw");
            Assert.That(SEntMan.GetComponent<ActiveSupplyPodComponent>(fallingUid).LaunchFinishTime, Is.GreaterThan(landsAt),
                "the falling pod should land later for having been paused");
        });
    }
}
