using Content.IntegrationTests.Fixtures;
using Content.Shared._Goobstation.Clothing.Systems;
using Content.Shared._KS14.GunDodger;
using Content.Shared.Clumsy;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Clothing;

[TestOf(typeof(ClothingGrantingSystem))]
public sealed class KsClothingGrantComponentTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestGrantingGlasses
  components:
  - type: Item
  - type: Clothing
    slots: [ eyes ]
  - type: ClothingGrantComponent
    component:
    - type: Clumsy
    - type: GunDodger

- type: entity
  id: KsTestGrantWearer
  components:
  - type: Inventory
  - type: ContainerContainer
";

    [Test]
    public async Task UnequipKeepsTheWearersOwnComponents()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var inventorySystem = SEntMan.System<InventorySystem>();

            foreach (var alreadyClumsy in new[] { true, false })
            {
                var wearerUid = SEntMan.SpawnEntity("KsTestGrantWearer", testMap.GridCoords);
                if (alreadyClumsy)
                    SEntMan.AddComponent<ClumsyComponent>(wearerUid);

                var glassesUid = SEntMan.SpawnEntity("KsTestGrantingGlasses", testMap.GridCoords);
                Assert.That(inventorySystem.TryEquip(wearerUid, glassesUid, "eyes", silent: true, force: true), Is.True);
                Assert.That(SEntMan.HasComponent<ClumsyComponent>(wearerUid), Is.True);
                Assert.That(SEntMan.HasComponent<GunDodgerComponent>(wearerUid), Is.True);

                Assert.That(inventorySystem.TryUnequip(wearerUid, "eyes", silent: true, force: true), Is.True);
                Assert.Multiple(() =>
                {
                    Assert.That(SEntMan.HasComponent<ClumsyComponent>(wearerUid), Is.EqualTo(alreadyClumsy),
                        "unequipping should leave exactly the clumsiness the wearer had before");
                    Assert.That(SEntMan.HasComponent<GunDodgerComponent>(wearerUid), Is.False,
                        "unequipping should take away what the garment granted");
                });
            }
        });
    }

    [Test]
    public async Task PocketedGarmentLeavesItsWearerAlone()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var inventorySystem = SEntMan.System<InventorySystem>();
            var glassesUid = SEntMan.SpawnEntity("KsTestGrantingGlasses", testMap.GridCoords);

            // Worn properly by somebody else first, so that it has a record of granting things.
            var previousUid = SEntMan.SpawnEntity("KsTestGrantWearer", testMap.GridCoords);
            Assert.That(inventorySystem.TryEquip(previousUid, glassesUid, "eyes", silent: true, force: true), Is.True);
            Assert.That(inventorySystem.TryUnequip(previousUid, "eyes", silent: true, force: true), Is.True);

            var clumsyUid = SEntMan.SpawnEntity("KsTestGrantWearer", testMap.GridCoords);
            SEntMan.AddComponent<ClumsyComponent>(clumsyUid);
            Assert.That(inventorySystem.TryEquip(clumsyUid, glassesUid, "pocket1", silent: true, force: true), Is.True);
            Assert.That(SEntMan.HasComponent<GunDodgerComponent>(clumsyUid), Is.False, "a garment in a pocket should grant nothing");

            Assert.That(inventorySystem.TryUnequip(clumsyUid, "pocket1", silent: true, force: true), Is.True);
            Assert.That(SEntMan.HasComponent<ClumsyComponent>(clumsyUid), Is.True,
                "taking a garment out of a pocket should not take the holder's own clumsiness");
        });
    }
}
