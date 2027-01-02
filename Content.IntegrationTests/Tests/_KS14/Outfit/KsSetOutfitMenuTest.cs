#nullable enable
using System;
using System.Linq;
using System.Reflection;
using SetOutfitMenu = Content.Client.Administration.UI.SetOutfit.SetOutfitMenu;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Managers;
using Content.Server.Administration.UI;
using Content.Server.EUI;
using Content.Shared._KS14.CCVar;
using Content.Shared.Administration;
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

- type: entity
  parent: BaseItem
  id: KsOutfitMenuTestTie
  name: outfit menu tie
  components:
  - type: KsAccessory
    category: Armband

- type: startingGear
  id: KsOutfitMenuTestTieGear
  ksAccessories:
  - KsOutfitMenuTestTie

- type: startingGear
  id: KsOutfitMenuTestFullHandsGear
  inhand:
  - KsOutfitMenuTestTrinket
  - KsOutfitMenuTestTrinket
  ksAccessories:
  - KsOutfitMenuTestTie

- type: startingGear
  id: KsOutfitMenuTestGear
  storage:
    back:
    - KsOutfitMenuTestTrinket
    - KsOutfitMenuTestTrinket
";

    private static readonly EntProtoId Human = "MobHuman";
    private const string Gear = "KsOutfitMenuTestGear";
    private const string TieGear = "KsOutfitMenuTestTieGear";
    private const string FullHandsGear = "KsOutfitMenuTestFullHandsGear";
    private const string TrinketName = "outfit menu trinket";
    private const string TieName = "outfit menu tie";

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

    [Test]
    public async Task ClosedWindowIsForgottenByTheAdminManager()
    {
        await Server.WaitAssertion(() =>
        {
            var eui = new SetOutfitEui(NetEntity.Invalid);
            Server.ResolveDependency<EuiManager>().OpenEui(eui, ServerSession!);
            Assert.That(IsSubscribed(eui), "control: an open window follows permission changes");
            eui.Close();
            Assert.That(IsSubscribed(eui), Is.False, "a closed window is let go of");
        });
    }

    [Test]
    public async Task WindowStaysOpenForWhoeverMayUseTheCommand()
    {
        var adminManager = Server.ResolveDependency<IAdminManager>();
        await Server.WaitAssertion(() =>
        {
            var adminData = adminManager.GetAdminData(ServerSession!, includeDeAdmin: true)!;
            var flags = adminData.Flags;
            var eui = new SetOutfitEui(NetEntity.Invalid);

            // Coming back as an admin with only the flag the command asks for.
            adminManager.DeAdmin(ServerSession!);
            Server.ResolveDependency<EuiManager>().OpenEui(eui, ServerSession!);
            adminData.Flags = AdminFlags.Admin;
            adminManager.ReAdmin(ServerSession!);
            Assert.That(eui.IsShutDown, Is.False, "ADMIN is all the command needs");

            adminManager.DeAdmin(ServerSession!);
            Assert.That(eui.IsShutDown, "losing it closes the window");

            adminData.Flags = flags;
            adminManager.ReAdmin(ServerSession!);
        });
    }

    [TestCase("en-US", Gear, "ks-outfit-unplaced", TrinketName, 2)]
    [TestCase("ru-RU", Gear, "ks-outfit-unplaced", TrinketName, 2)]
    [TestCase("en-US", TieGear, "ks-outfit-unattached", TieName, 1)]
    [TestCase("ru-RU", TieGear, "ks-outfit-unattached", TieName, 1)]
    [TestCase("en-US", FullHandsGear, "ks-outfit-unplaced", TieName, 1)]
    public async Task AdminIsToldInTheirLanguageWhatDidNotGoOn(string culture, string gear, string message, string itemName, int count)
    {
        var testMap = await Pair.CreateTestMap();
        await OverrideCVar(Side.Client, KsCCVars.ClientLocale, culture);
        var command = "";
        await Server.WaitPost(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            command = $"setoutfit {SEntMan.GetNetEntity(mobUid)} {gear}";
        });
        await Pair.RunTicksSync(5);
        await Client.WaitPost(() => Client.ResolveDependency<IConsoleHost>().ExecuteCommand(command));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var localizationManager = Client.ResolveDependency<ILocalizationManager>();
            var expected = localizationManager.GetString(message,
                ("items", localizationManager.GetString("ks-outfit-item", ("item", itemName), ("count", count))));
            Assert.That(CEntMan.System<PopupSystem>().CursorLabels.Select(label => label.Text), Does.Contain(expected));
        });
    }

    private bool IsSubscribed(SetOutfitEui eui)
    {
        var adminManager = Server.ResolveDependency<IAdminManager>();
        var handlers = (Delegate?)adminManager.GetType()
            .GetField(nameof(IAdminManager.OnPermsChanged), BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(adminManager);
        return handlers != null && handlers.GetInvocationList().Any(handler => ReferenceEquals(handler.Target, eui));
    }
}
