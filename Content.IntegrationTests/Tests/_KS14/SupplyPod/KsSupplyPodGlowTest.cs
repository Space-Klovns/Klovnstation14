#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.SupplyPod;
using Content.Server._KS14.SupplyPod.Glow;
using Content.Shared._KS14.SupplyPod.Glow;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.SupplyPod;

/// <summary>
///     The engine glow belongs to a pod coming down: a grounded pod and one lifting off carry none, the descent that
///         follows does.
/// </summary>
[TestFixture]
[TestOf(typeof(SupplyPodGlowSystem))]
public sealed class KsSupplyPodGlowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    // Ids that exist only in the test prototypes below.
    private readonly EntProtoId _pod = "KsTestGlowPod";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestGlowPodEffect

- type: entity
  id: KsTestGlowPod
  components:
  - type: SupplyPod
    launchDuration: 1s
    fallDuration: 30s
  - type: SupplyPodGlow
    glowProto: KsTestGlowPodEffect
";

    [Test]
    public async Task AGlowShowsOnlyOnTheDescent()
    {
        var testMap = await Pair.CreateTestMap();
        var supplyPodSystem = Server.System<SupplyPodSystem>();

        EntityUid podUid = default;
        await Server.WaitPost(() =>
        {
            podUid = supplyPodSystem.SpawnUnlaunchedPod(_pod, testMap.GridCoords);
        });

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<SupplyPodGlowComponent>(podUid).GlowEntity, Is.Null, "a grounded pod has no glow"));

        await Server.WaitPost(() => Assert.That(supplyPodSystem.TryLaunchPod(podUid), Is.True));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<SupplyPodGlowComponent>(podUid).GlowEntity, Is.Null, "a pod lifting off has no glow"));

        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) (2f * tickRate));

        await Server.WaitAssertion(() =>
        {
            var glowUid = SEntMan.GetComponent<SupplyPodGlowComponent>(podUid).GlowEntity;
            Assert.That(glowUid, Is.Not.Null, "control: the descent that follows should carry the glow");
            Assert.That(SEntMan.EntityExists(glowUid), Is.True);
        });
    }
}
