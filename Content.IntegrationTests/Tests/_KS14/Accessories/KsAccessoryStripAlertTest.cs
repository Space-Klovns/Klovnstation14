#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Accessories;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Accessories;

/// <summary>
///     The wearer is told when somebody starts taking an accessory off their jumpsuit.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAccessorySystem))]
public sealed class KsAccessoryStripAlertTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Jumpsuit = "ClothingUniformJumpsuitColorGrey";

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
            wearer = SEntMan.SpawnEntity(Human, coordinates);
            stripper = SEntMan.SpawnEntity(Human, coordinates);
            uniform = SEntMan.SpawnEntity(Jumpsuit, coordinates);
            accessory = SEntMan.SpawnEntity(_accessory, coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(wearer, uniform, "jumpsuit", silent: true, force: true));
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(null, uniform, accessory));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, wearer);
        });
        await RunUntilSynced();
        var stripperNet = SEntMan.GetNetEntity(stripper);
        var accessoryNet = SEntMan.GetNetEntity(accessory);

        await Server.WaitPost(() =>
        {
            var detachText = Server.ResolveDependency<ILocalizationManager>().GetString("ks-accessory-detach-verb",
                ("accessory", SEntMan.System<KsAccessorySystem>().GetAccessoryName(accessory)));
            var verbs = SEntMan.System<SharedVerbSystem>().GetLocalVerbs(uniform, stripper, typeof(EquipmentVerb), force: true);
            verbs.First(v => v.Text == detachText).Act!();
        });
        await Pair.RunTicksSync(5);

        // The wearer's own client formats the line, naming the stripper and the accessory.
        await Client.WaitPost(() =>
        {
            var expected = Client.ResolveDependency<ILocalizationManager>().GetString("strippable-component-alert-owner-interact",
                ("user", CEntMan.GetEntity(stripperNet)), ("item", CEntMan.GetEntity(accessoryNet)));
            Assert.That(
                CEntMan.System<Content.Client.Popups.PopupSystem>().WorldLabels.Select(label => label.Text),
                Has.Member(expected));
        });
    }
}
