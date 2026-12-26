#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.Components;
using Content.Shared.Power.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     A receiver only looks for its internal battery if it has been marked as possibly having one, so it has to be
///         marked whether the battery arrives with it or later.
/// </summary>
[TestFixture]
public sealed class KsApcInternalBatteryTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsBackedUpReceiverDummy
  components:
  - type: ApcPowerReceiver
  - type: Battery
    netsync: false
    maxCharge: 1000
    startingCharge: 1000
  - type: ApcPowerReceiverBattery

- type: entity
  id: KsBareReceiverDummy
  components:
  - type: ApcPowerReceiver
  - type: Battery
    netsync: false
    maxCharge: 1000
    startingCharge: 1000
";

    // Test-only prototype ids, so not static: the linter would not find them.
    private readonly string _backedUp = "KsBackedUpReceiverDummy";
    private readonly string _bare = "KsBareReceiverDummy";

    [Test]
    public async Task InternalBatteryPowersReceiverHoweverItWasAdded()
    {
        var entityManager = Server.ResolveDependency<IEntityManager>();
        var map = await Pair.CreateTestMap();
        EntityUid withBattery = default;
        EntityUid without = default;

        await Server.WaitPost(() =>
        {
            withBattery = entityManager.SpawnEntity(_backedUp, map.GridCoords);
            without = entityManager.SpawnEntity(_bare, map.GridCoords);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(entityManager.GetComponent<ApcPowerReceiverComponent>(withBattery).Powered, "spawned with a battery");
                Assert.That(!entityManager.GetComponent<ApcPowerReceiverComponent>(without).Powered, "no battery yet");
            });
            entityManager.AddComponent<ApcPowerReceiverBatteryComponent>(without);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
            Assert.That(entityManager.GetComponent<ApcPowerReceiverComponent>(without).Powered, "battery added later"));
    }
}
