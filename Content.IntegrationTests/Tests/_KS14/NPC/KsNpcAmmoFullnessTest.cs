using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Queries.Considerations;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.NPC;

[TestOf(typeof(KsTargetAmmoFullnessCon))]
public sealed class KsNpcAmmoFullnessTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestFullerMagazine
  components:
  - type: Item
  - type: BallisticAmmoProvider
    capacity: 10
    unspawnedCount: 10

- type: entity
  id: KsTestEmptierMagazine
  components:
  - type: Item
  - type: BallisticAmmoProvider
    capacity: 10
    unspawnedCount: 3

- type: utilityQuery
  id: KsTestFullestMagazine
  query:
  - !type:InventoryQuery
  - !type:ComponentFilter
    components:
    - type: BallisticAmmoProvider
  considerations:
  - !type:KsTargetAmmoFullnessCon
    curve: !type:QuadraticCurve
      slope: 1
      exponent: 1
";

    [Test]
    public async Task FullerMagazineWins()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var inventorySystem = SEntMan.System<InventorySystem>();
            var utilitySystem = SEntMan.System<NPCUtilitySystem>();

            foreach (var fullerFirst in new[] { true, false })
            {
                var ownerUid = SEntMan.SpawnEntity("MobHuman", testMap.GridCoords);
                var fullerUid = SEntMan.SpawnEntity("KsTestFullerMagazine", testMap.GridCoords);
                var emptierUid = SEntMan.SpawnEntity("KsTestEmptierMagazine", testMap.GridCoords);

                var (first, second) = fullerFirst ? (fullerUid, emptierUid) : (emptierUid, fullerUid);
                Assert.That(inventorySystem.TryEquip(ownerUid, first, "pocket1", silent: true, force: true), Is.True);
                Assert.That(inventorySystem.TryEquip(ownerUid, second, "pocket2", silent: true, force: true), Is.True);

                var blackboard = new NPCBlackboard();
                blackboard.SetValue(NPCBlackboard.Owner, ownerUid);
                var best = utilitySystem.GetEntities(blackboard, "KsTestFullestMagazine").GetHighest();

                Assert.That(best, Is.EqualTo(fullerUid), $"the emptier magazine was picked (fuller first: {fullerFirst})");
            }
        });
    }
}
