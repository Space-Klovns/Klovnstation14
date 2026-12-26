#nullable enable
using System.Linq;
using SetOutfitMenu = Content.Client.Administration.UI.SetOutfit.SetOutfitMenu;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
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
