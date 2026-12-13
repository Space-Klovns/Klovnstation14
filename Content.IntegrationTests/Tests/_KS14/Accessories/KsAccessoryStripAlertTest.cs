#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Accessories;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Accessories;

/// <summary>
///     The wearer is told when somebody starts taking an accessory off their jumpsuit.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedAccessorySystem))]
public sealed class KsAccessoryStripAlertTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _accessory = "KsAccessoryAlertTestArmband";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAccessoryAlertTestArmband
  components:
  - type: Item
  - type: KsAccessory
    category: Armband
";

    [Test]
    public async Task WearerGetsAlertWhenStrippedOpenly()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid wearer = default, stripper = default, uniform = default, accessory = default;
        await Server.WaitPost(() =>
        {
            wearer = SEntMan.SpawnEntity("MobHuman", coordinates);
            stripper = SEntMan.SpawnEntity("MobHuman", coordinates);
            uniform = SEntMan.SpawnEntity("ClothingUniformJumpsuitColorGrey", coordinates);
            accessory = SEntMan.SpawnEntity(_accessory, coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(wearer, uniform, "jumpsuit", silent: true, force: true));
            Assert.That(SEntMan.System<KsSharedAccessorySystem>().TryAttach(null, uniform, accessory));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, wearer);
        });
        await RunUntilSynced();

        await Server.WaitPost(() =>
        {
            var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(uniform, stripper, typeof(EquipmentVerb), force: true);
            var verb = verbs.First(v => v.Priority == 1);
            verb.Act!();
        });
        await Pair.RunTicksSync(5);

        await Client.WaitPost(() => Assert.That(
            CEntMan.System<Content.Client.Popups.PopupSystem>().WorldLabels.Select(label => label.Text),
            Has.Some.Contains("fumbling")));
    }
}
