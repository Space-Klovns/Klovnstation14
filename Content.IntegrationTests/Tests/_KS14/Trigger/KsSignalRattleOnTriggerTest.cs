using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Trigger.Systems;
using Content.Shared.DeviceLinking;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Trigger;

[TestFixture]
[TestOf(typeof(SignalRattleOnTriggerSystem))]
public sealed class KsSignalRattleOnTriggerTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Monitor = "HealthMonitor";
    private static readonly EntProtoId Wearer = "MobHuman";
    private readonly EntProtoId _receiver = "KsSignalRattleTestReceiver";

    [TestPrototypes]
    private const string Prototypes = @"
# Gone once it hears a signal.
- type: entity
  id: KsSignalRattleTestReceiver
  components:
  - type: DeviceLinkSink
    ports:
    - Trigger
  - type: TriggerOnSignal
  - type: DeleteOnTrigger
";

    /// <summary>
    ///     A worn health monitor hears of its wearer's state only through the clothing relay, and sends each state on
    ///         its own port.
    /// </summary>
    [Test]
    public async Task AWornMonitorSignalsCritAndDeathApart()
    {
        var map = await Pair.CreateTestMap();
        EntityUid wearerUid = default, critReceiverUid = default, deathReceiverUid = default;

        await Server.WaitAssertion(() =>
        {
            wearerUid = SSpawnAtPosition(Wearer, map.GridCoords);
            var monitorUid = SSpawnAtPosition(Monitor, map.GridCoords);
            critReceiverUid = SSpawnAtPosition(_receiver, map.GridCoords);
            deathReceiverUid = SSpawnAtPosition(_receiver, map.GridCoords);

            var linkSystem = Server.System<SharedDeviceLinkSystem>();
            linkSystem.SaveLinks(null, monitorUid, critReceiverUid, new List<(string, string)> { ("Crit", "Trigger") });
            linkSystem.SaveLinks(null, monitorUid, deathReceiverUid, new List<(string, string)> { ("Dead", "Trigger") });

            Assert.That(Server.System<InventorySystem>().TryEquip(wearerUid, monitorUid, "neck", silent: true, force: true),
                "precondition: the monitor is worn");
            Server.System<MobStateSystem>().ChangeMobState(wearerUid, MobState.Critical);
        });
        await Server.WaitRunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(critReceiverUid), Is.False, "no crit signal when the wearer went crit");
            Assert.That(SEntMan.EntityExists(deathReceiverUid), Is.True, "a death signal when the wearer only went crit");
            Server.System<MobStateSystem>().ChangeMobState(wearerUid, MobState.Dead);
        });
        await Server.WaitRunTicks(5);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.EntityExists(deathReceiverUid), Is.False, "no death signal when the wearer died"));
    }
}
