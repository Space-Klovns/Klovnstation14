#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Windows.Vendor;
using Content.Client._RMC14.Vendors;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._RMC14.Vendors;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     Every automated vendor opens the tgui window under both themes, with its section names localised where they are
///         locale ids and as written where they aren't, and its rows vend and follow the stock as the stock window did.
/// </summary>
[TestOf(typeof(KsTguiCMVendorWindow))]
public sealed class KsTguiCMVendorWindowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _vendor = "KsTestTguiCMVendor";
    private readonly EntProtoId _currencyVendor = "KsTestTguiCMVendorCurrency";

    /// <summary>
    ///     A real currency name, with plural forms: the fence's.
    /// </summary>
    private static readonly LocId CurrencyName = "ks-extraction-fence-currency";
    private static readonly LocId PointsPrice = "ks-tgui-cm-vendor-price";
    private static readonly LocId PointsBalance = "ks-cm-vendor-points-remaining";
    private static readonly EntProtoId Human = "MobHuman";

    /// <summary>
    ///     A real locale id, so the test reads its text rather than copying it.
    /// </summary>
    private static readonly LocId LocalisedSectionName = "ks-cm-vendor-section-utilities";

    private const string PlainSectionName = "Plain section";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTguiCMVendorItem

- type: entity
  id: KsTestTguiCMVendor
  components:
  - type: UserInterface
    interfaces:
      enum.CMAutomatedVendorUI.Key:
        type: CMAutomatedVendorBui
  - type: CMAutomatedVendor
    sections:
    - name: ks-cm-vendor-section-utilities
      entries:
      - id: KsTestTguiCMVendorItem
        amount: 1
      - id: KsTestTguiCMVendorItem
        amount: 0
      - id: KsTestTguiCMVendorItem
        points: 5
    - name: Plain section
      choices: { KsTestTguiCMVendorChoice: 1 }
      entries:
      - id: KsTestTguiCMVendorItem

- type: entity
  id: KsTestTguiCMVendorCurrency
  components:
  - type: UserInterface
    interfaces:
      enum.CMAutomatedVendorUI.Key:
        type: CMAutomatedVendorBui
  - type: CMAutomatedVendor
    pointsType: KsTestTguiCMVendorCurrency
    sections:
    - name: Plain section
      entries:
      - id: KsTestTguiCMVendorItem
        points: 5
  - type: KsVendorCurrency
    name: ks-extraction-fence-currency
";

    /// <summary>
    ///     Fires a button's press as a click would, which a headless test has no mouse for.
    /// </summary>
    private static void Press(BaseButton button)
    {
        var field = typeof(BaseButton).GetField("OnPressed", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((Action<BaseButton.ButtonEventArgs>?)field.GetValue(button))?.Invoke(null!);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task TheWindowShowsAndVendsTheStock(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2);

        var testMap = await Pair.CreateTestMap();
        EntityUid vendorUid = default;
        await Server.WaitPost(() =>
        {
            vendorUid = SEntMan.SpawnAtPosition(_vendor, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 0.5f)));
            var userUid = SEntMan.SpawnAtPosition(Human, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(vendorUid, CMAutomatedVendorUI.Key, userUid);
        });
        await Pair.RunTicksSync(10);

        KsTguiCMVendorWindow window = null!;
        await Client.WaitAssertion(() =>
        {
            var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.ToList();
            Assert.That(windows.OfType<CMAutomatedVendorWindow>().Any(), Is.False, "the stock window opened");
            window = windows.OfType<KsTguiCMVendorWindow>().Single();

            var localisationManager = Client.ResolveDependency<ILocalizationManager>();
            Assert.That(window.Sections, Has.Count.EqualTo(2));
            Assert.That(window.Sections[0].Section.Title, Is.EqualTo(localisationManager.GetString(LocalisedSectionName)));
            Assert.That(window.Sections[0].Section.Title, Is.Not.EqualTo(LocalisedSectionName.Id), "the locale id was shown raw");
            Assert.That(window.Sections[1].Section.Title, Is.EqualTo(PlainSectionName), "a plain name isn't shown as written");

            var entries = window.Sections[0].Entries;
            Assert.That(entries[2]!.PriceText, Is.EqualTo(localisationManager.GetString(PointsPrice, ("points", 5))),
                "a vendor with no currency of its own should price in points");
            Assert.That(window.BalanceText, Is.EqualTo(localisationManager.GetString(PointsBalance, ("points", 0))),
                "a vendor with no currency of its own should show the balance in points");
            Assert.That(entries[0]!.Disabled, Is.False, "an entry in stock can't be taken");
            Assert.That(entries[1]!.Disabled, Is.True, "an entry out of stock can be taken");
            Assert.That(entries[2]!.Disabled, Is.True, "an entry the player has no points for can be taken");
            Assert.That(window.Sections[1].Entries[0]!.Disabled, Is.False, "a choice not yet made can't be taken");

            Press(entries[0]!);
        });
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            var vendorComponent = SEntMan.GetComponent<CMAutomatedVendorComponent>(vendorUid);
            Assert.That(vendorComponent.Sections[0].Entries[0].Amount, Is.EqualTo(0), "the press didn't vend");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Sections[0].Entries[0]!.Disabled, Is.True, "the row didn't follow the stock running out");
        });
    }

    /// <summary>
    ///     A vendor naming its currency prices its stock and shows the balance in it, with the noun's plural form for
    ///         the number shown, not in points.
    /// </summary>
    [Test]
    public async Task TheWindowNamesTheVendorsCurrency()
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, true);
        await Pair.RunTicksSync(2);

        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var vendorUid = SEntMan.SpawnAtPosition(_currencyVendor, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 0.5f)));
            var userUid = SEntMan.SpawnAtPosition(Human, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(vendorUid, CMAutomatedVendorUI.Key, userUid);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsTguiCMVendorWindow>().Single();
            var localisationManager = Client.ResolveDependency<ILocalizationManager>();

            var priceText = window.Sections[0].Entries[0]!.PriceText;
            Assert.That(priceText, Does.Contain(localisationManager.GetString(CurrencyName, ("amount", 5))), "the price should name the vendor's currency");
            Assert.That(priceText, Is.Not.EqualTo(localisationManager.GetString(PointsPrice, ("points", 5))), "the price should not be in points");

            var balanceText = window.BalanceText;
            Assert.That(balanceText, Does.Contain(localisationManager.GetString(CurrencyName, ("amount", 0))), "the balance should name the vendor's currency");
            Assert.That(balanceText, Is.Not.EqualTo(localisationManager.GetString(PointsBalance, ("points", 0))), "the balance should not be in points");
        });
    }

    /// <summary>
    ///     Content: every shipped automated vendor names its sections, and its entries that have their own name, with locale
    ///         ids, so they follow the player's language.
    /// </summary>
    [Test]
    public async Task EveryShippedVendorNameIsLocalised()
    {
        var localisationManager = Client.ResolveDependency<ILocalizationManager>();
        var unlocalised = new List<string>();
        var vendors = 0;

        await Client.WaitAssertion(() =>
        {
            var prototypeManager = Client.ResolveDependency<IPrototypeManager>();
            foreach (var prototype in prototypeManager.EnumeratePrototypes<EntityPrototype>())
            {
                if (Pair.IsTestPrototype(prototype) ||
                    !prototype.TryComp<CMAutomatedVendorComponent>(out var vendor, CEntMan.ComponentFactory))
                {
                    continue;
                }

                vendors++;
                foreach (var section in vendor.Sections)
                {
                    if (!localisationManager.HasString(section.Name))
                        unlocalised.Add($"{prototype.ID}: section {section.Name}");

                    foreach (var entry in section.Entries)
                    {
                        if (entry.Name is { } entryName && !localisationManager.HasString(entryName))
                            unlocalised.Add($"{prototype.ID}: entry {entryName}");
                    }
                }
            }
        });

        Assert.That(vendors, Is.GreaterThan(0), "no automated vendor is shipped");
        Assert.That(unlocalised, Is.Empty, "named with text rather than a locale id");
    }
}
