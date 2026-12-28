#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.NightVision;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.NightVision;

/// <summary>
///     The wearer's client is told every worn night vision source it has, not only the first.
/// </summary>
[TestFixture]
[TestOf(typeof(WearablePhosphorNightVisionSystem))]
public sealed class KsNightVisionSourcesTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private readonly EntProtoId _eyesPrototype = "KsTestNightVisionSourceEyes";
    private readonly EntProtoId _headPrototype = "KsTestNightVisionSourceHead";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestNightVisionSourceEyes
  components:
  - type: Item
  - type: Clothing
    slots: [ eyes ]
  - type: WearablePhosphorNightVision

- type: entity
  id: KsTestNightVisionSourceHead
  components:
  - type: Item
  - type: Clothing
    slots: [ HEAD ]
  - type: WearablePhosphorNightVision
";

    [Test]
    public async Task EverySourceReachesTheClient()
    {
        var testMap = await Pair.CreateTestMap();
        var wearerUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            wearerUid = SEntMan.SpawnAtPosition(HumanPrototype, coordinates);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, wearerUid);
            var inventorySystem = SEntMan.System<InventorySystem>();
            Assert.That(inventorySystem.TryEquip(wearerUid, SEntMan.SpawnAtPosition(_eyesPrototype, coordinates), "eyes", force: true));
        });
        await Pair.RunTicksSync(10);

        var headUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            headUid = SEntMan.SpawnAtPosition(_headPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(wearerUid, headUid, "head", force: true));
        });
        await Pair.RunTicksSync(10);
        await AssertClientSources(wearerUid, 2);

        await Server.WaitPost(() => Assert.That(SEntMan.System<InventorySystem>().TryUnequip(wearerUid, "head", force: true)));
        await Pair.RunTicksSync(10);
        await AssertClientSources(wearerUid, 1);
    }

    private async Task AssertClientSources(EntityUid wearerUid, int count)
    {
        await Client.WaitAssertion(() => Assert.That(
            CEntMan.GetComponent<PhosphorNightVisionRecipientComponent>(Pair.ToClientUid(wearerUid)).SourceUids, Has.Count.EqualTo(count)));
    }
}
