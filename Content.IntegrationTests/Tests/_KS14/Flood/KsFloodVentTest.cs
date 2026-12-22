using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Infection;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.VentCrawling;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// What the Flood adds to vent crawling, which is tested on its own.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedFloodInfectorSystem))]
public sealed class KsFloodVentTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Human = "MobHuman";

    [Test]
    public async Task OnlyAFreeInfectorMayEnterVents()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var infectorUid = SSpawnAtPosition(Infector, map.GridCoords);
            SEntMan.RemoveComponent<HTNComponent>(infectorUid);
            Assert.That(SEntMan.HasComponent<KsVentCrawlerComponent>(infectorUid), Is.True);

            var ev = new KsCanEnterVentEvent(EntityUid.Invalid);
            SEntMan.EventBus.RaiseLocalEvent(infectorUid, ref ev);
            Assert.That(ev.Cancelled, Is.False, "a free infector is refused");

            var hostUid = SSpawnAtPosition(Human, map.GridCoords);
            var infectorComponent = SEntMan.GetComponent<KsFloodInfectorComponent>(infectorUid);
            Assert.That(SEntMan.System<KsFloodInfectorSystem>().TryLatch((infectorUid, infectorComponent), hostUid), Is.True,
                "precondition: latched");
            SEntMan.EventBus.RaiseLocalEvent(infectorUid, ref ev);
            Assert.That(ev.Cancelled, Is.True, "a latched infector could leave its host through a vent");
        });
    }
}
