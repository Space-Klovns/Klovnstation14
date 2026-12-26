#nullable enable
using System.Linq;
using SetOutfitMenu = Content.Client.Administration.UI.SetOutfit.SetOutfitMenu;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Outfit;

/// <summary>
///     The Set Outfit window, on both sides, and what the admin who used it is told.
/// </summary>
[TestFixture]
[TestOf(typeof(SetOutfitMenu))]
public sealed class KsSetOutfitMenuTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsOutfitMenuTestTrinket
  name: outfit menu trinket

- type: startingGear
  id: KsOutfitMenuTestGear
  storage:
    back:
    - KsOutfitMenuTestTrinket
    - KsOutfitMenuTestTrinket
";

    private static readonly EntProtoId Human = "MobHuman";
    private const string Gear = "KsOutfitMenuTestGear";
    private const string TrinketName = "outfit menu trinket";

    [Test]
    public async Task SearchingForgetsTheSelectionAndClearingItListsEverything()
    {
        await Client.WaitAssertion(() =>
        {
            var menu = new SetOutfitMenu();
            var list = menu.FindControl<ItemList>("OutfitList");
            var search = menu.FindControl<LineEdit>("SearchBar");
            var confirm = menu.FindControl<Button>("ConfirmButton");
            var everything = list.Select(item => item.Text).ToArray();

            list.Single(item => item.Text == Gear).Selected = true;
            Assert.That(confirm.Disabled, Is.False, "control: a selected outfit can be confirmed");

            search.SetText(Gear, invokeEvent: true);
            Assert.That(list.Select(item => item.Text), Is.EqualTo(new[] { Gear }), "control: the search filters");
            Assert.That(confirm.Disabled, "nothing is selected any more, so nothing can be confirmed");

            search.SetText(string.Empty, invokeEvent: true);
            Assert.That(list.Select(item => item.Text), Is.EqualTo(everything), "an empty search lists every outfit");
            menu.Dispose();
        });
    }

    [TestCase("en-US")]
    [TestCase("ru-RU")]
    public async Task AdminIsToldInTheirLanguageWhatEndedUpOnTheFloor(string culture)
    {
        var testMap = await Pair.CreateTestMap();
        await OverrideCVar(Side.Client, KsCCVars.ClientLocale, culture);
        var command = "";
        await Server.WaitPost(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            command = $"setoutfit {SEntMan.GetNetEntity(mobUid)} {Gear}";
        });
        await Pair.RunTicksSync(5);
        await Client.WaitPost(() => Client.ResolveDependency<IConsoleHost>().ExecuteCommand(command));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var localizationManager = Client.ResolveDependency<ILocalizationManager>();
            var expected = localizationManager.GetString("ks-outfit-unplaced",
                ("items", localizationManager.GetString("ks-outfit-unplaced-item", ("item", TrinketName), ("count", 2))));
            Assert.That(CEntMan.System<PopupSystem>().CursorLabels.Select(label => label.Text), Does.Contain(expected));
        });
    }
}
