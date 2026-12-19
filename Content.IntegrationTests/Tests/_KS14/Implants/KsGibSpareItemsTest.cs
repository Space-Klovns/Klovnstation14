using Content.IntegrationTests.Fixtures;
using Content.Shared.Inventory;
using Content.Shared.Trigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Implants;

/// <summary>
///     Mechanism: a gibbing trigger that deletes the user's items spares the ones its <c>spareItems</c> whitelist
///         matches, and with no whitelist (the default) deletes them all.
/// </summary>
[TestFixture]
public sealed class KsGibSpareItemsTest : GameTest
{
    private readonly EntProtoId _sparingGib = "KsTestGibSparing";
    private readonly EntProtoId _plainGib = "KsTestGibPlain";
    private readonly EntProtoId _sparedItem = "KsTestGibSparedClothing";
    private readonly EntProtoId _meltedItem = "KsTestGibMeltedClothing";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestGibSparedClothing
  parent: ClothingHandsGlovesColorBlack
  components:
  - type: Tag
    tags:
    - KsTestGibSpared

- type: entity
  id: KsTestGibMeltedClothing
  parent: ClothingShoesColorBlack

- type: Tag
  id: KsTestGibSpared

- type: entity
  id: KsTestGibPlain
  components:
  - type: GibOnTrigger
    targetUser: true
    deleteItems: true
    doGibVisFx: false

- type: entity
  parent: KsTestGibPlain
  id: KsTestGibSparing
  components:
  - type: GibOnTrigger
    spareItems:
      tags:
      - KsTestGibSpared
";

    [Test]
    public async Task TestWhitelistSparesItemsAndDefaultDeletesAll()
    {
        var map = await Pair.CreateTestMap();
        var spared = await GibWearer(map, _sparingGib);
        var plain = await GibWearer(map, _plainGib);

        Assert.Multiple(() =>
        {
            Assert.That(spared.Spared, Is.False, "a whitelisted item should survive");
            Assert.That(spared.Melted, Is.True, "an item the whitelist does not match should be deleted");
            Assert.That(plain.Spared, Is.True, "with no whitelist, every item is deleted");
            Assert.That(plain.Melted, Is.True);
        });
    }

    /// <returns>Whether the gloves (the whitelisted kind) and the shoes were deleted.</returns>
    private async Task<(bool Spared, bool Melted)> GibWearer(Robust.UnitTesting.Pool.TestMapData map, EntProtoId gib)
    {
        EntityUid gloves = default, shoes = default, trigger = default, mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            var inventorySystem = SEntMan.System<InventorySystem>();
            gloves = SEntMan.SpawnAtPosition(_sparedItem, map.GridCoords);
            shoes = SEntMan.SpawnAtPosition(_meltedItem, map.GridCoords);
            Assert.That(inventorySystem.TryEquip(mob, gloves, "gloves", force: true), Is.True);
            Assert.That(inventorySystem.TryEquip(mob, shoes, "shoes", force: true), Is.True);
            trigger = SEntMan.SpawnAtPosition(gib, map.GridCoords);
            SEntMan.System<TriggerSystem>().Trigger(trigger, mob);
        });

        await Pair.RunTicksSync(5);

        var result = (false, false);
        await Server.WaitPost(() => result = (SEntMan.Deleted(gloves), SEntMan.Deleted(shoes)));
        return result;
    }
}
