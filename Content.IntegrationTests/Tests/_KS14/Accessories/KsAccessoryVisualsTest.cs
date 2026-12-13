#nullable enable
using Content.Client._KS14.Accessories;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Accessories;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Accessories;

/// <summary>
///     <see cref="KsAccessoryVisualsSystem"/>: an attached accessory is a layer on the wearer, over the jumpsuit.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAccessoryVisualsSystem))]
public sealed class KsAccessoryVisualsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string Slot = "jumpsuit";
    private const string ArmbandRsi = "_KS14/Clothing/Accessories/armbands.rsi";

    private readonly EntProtoId _mob = "MobHuman";
    private readonly EntProtoId _uniform = "ClothingUniformJumpsuitColorGrey";
    private readonly EntProtoId _accessory = "KsAccessoryVisualsTestArmband";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAccessoryVisualsTestArmband
  components:
  - type: Item
  - type: Sprite
    sprite: _KS14/Clothing/Accessories/armbands.rsi
    state: red
  - type: KsAccessory
    category: Armband
    wornVisuals:
      '':
      - state: red-accessory
";

    [Test]
    public async Task AccessoryIsALayerOverTheUniformAndFollowsItAway()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid mob = default, uniform = default, accessory = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(_mob, coordinates);
            uniform = SEntMan.SpawnEntity(_uniform, coordinates);
            accessory = SEntMan.SpawnEntity(_accessory, coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(mob, uniform, Slot, silent: true, force: true));
        });
        await Pair.RunTicksSync(5);

        var key = "";
        await Server.WaitPost(() => key = $"ks-accessory-{Slot}-{SEntMan.GetNetEntity(accessory)}-0");
        var clientMob = Pair.ToClientUid(mob);

        void AssertLayer(bool present, string message)
        {
            var sprite = CEntMan.GetComponent<SpriteComponent>(clientMob);
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var found = spriteSystem.LayerMapTryGet((clientMob, sprite), key, out var index, false);
            Assert.That(found, Is.EqualTo(present), message);
            if (!present)
                return;

            var layer = (SpriteComponent.Layer)sprite[index];
            Assert.That(layer.RSI?.Path.ToString(), Does.EndWith(ArmbandRsi), "the accessory's RSI, not the uniform's");

            // Directly over the uniform: only the uniform's own layers (and their displacement layers) between.
            var slots = CEntMan.GetComponent<Content.Client.Inventory.InventorySlotsComponent>(clientMob);
            var uniformKeys = slots.VisualLayerKeys[Slot];
            Assert.That(spriteSystem.LayerMapTryGet((clientMob, sprite), $"{Slot}-0", out var uniformIndex, false), "uniform layer");
            Assert.That(index, Is.GreaterThan(uniformIndex));
            for (var between = uniformIndex + 1; between < index; between++)
            {
                var betweenKey = "";
                foreach (var candidate in uniformKeys)
                {
                    if (spriteSystem.LayerMapTryGet((clientMob, sprite), candidate, out var candidateIndex, false) && candidateIndex == between)
                        betweenKey = candidate;
                }

                Assert.That(betweenKey, Is.Not.Empty, "only the uniform's layers sit between");
            }
        }

        await Client.WaitAssertion(() => AssertLayer(false, "nothing before attaching"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryAttach(mob, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(true, "after attaching"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryDetach(mob, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(false, "after detaching"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryAttach(mob, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(true, "attached again"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<InventorySystem>().TryUnequip(mob, Slot, force: true)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(false, "after the uniform came off"));
    }
}
