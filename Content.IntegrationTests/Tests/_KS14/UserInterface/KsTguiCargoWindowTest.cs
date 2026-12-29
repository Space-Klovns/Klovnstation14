using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Windows.Cargo;
using Content.Client.Cargo.BUI;
using Content.Client.Cargo.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Cargo;
using Content.Shared._KS14.CCVar;
using Content.Shared.Cargo;
using Content.Shared.Cargo.BUI;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     The cargo console BUI opens the tgui window under both themes, and every action the
///         tgui window offers raises its event.
/// </summary>
[TestOf(typeof(KsTguiCargoConsoleWindow))]
public sealed class KsTguiCargoWindowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static readonly EntProtoId ConsolePrototype = "ComputerCargoOrders";

    [TestCase(true)]
    [TestCase(false)]
    public async Task BuiPicksWindowByTheme(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2);

        CargoOrderConsoleBoundUserInterface bui = null;
        EntityUid console = default;
        EntityUid station = default;
        List<ProtoId<CargoProductPrototype>> products = null;
        await Client.WaitPost(() =>
        {
            var entityManager = Client.EntMan;
            console = entityManager.SpawnEntity(ConsolePrototype, new MapCoordinates(0f, 0f, MapId.Nullspace));
            station = entityManager.SpawnEntity(null, new MapCoordinates(0f, 0f, MapId.Nullspace));
            entityManager.AddComponent<StationBankAccountComponent>(station);

            var protoMan = Client.ProtoMan;
            var allowed = entityManager.GetComponent<CargoOrderConsoleComponent>(console).AllowedGroups;
            products = protoMan.EnumeratePrototypes<CargoProductPrototype>()
                .Where(product => allowed.Contains(product.Group))
                .Take(3)
                .Select(product => new ProtoId<CargoProductPrototype>(product.ID))
                .ToList();
            Assert.That(products, Is.Not.Empty, "precondition: the console sells something");

            var account = entityManager.GetComponent<CargoOrderConsoleComponent>(console).Account;
            var pending = new CargoOrderData(1, products[0], 2, "Requester", "Because", account);
            var approved = new CargoOrderData(2, products[0], 1, "Other", "Shipping", account) { Approved = true };
            var state = new CargoConsoleInterfaceState("Cargo", 1, 6, entityManager.GetNetEntity(station), [pending, approved], products);

            bui = new CargoOrderConsoleBoundUserInterface(console, CargoConsoleUiKey.Orders);
            typeof(BoundUserInterface).GetMethod("Open", Any)!.Invoke(bui, null);
            typeof(BoundUserInterface).GetMethod("UpdateState", Any)!.Invoke(bui, [state]);
        });
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var tguiWindow = (KsTguiCargoConsoleWindow)typeof(CargoOrderConsoleBoundUserInterface).GetField("_ksTguiMenu", Any)!.GetValue(bui);
            var stockWindow = (CargoConsoleMenu)typeof(CargoOrderConsoleBoundUserInterface).GetField("_menu", Any)!.GetValue(bui);
            Assert.That(tguiWindow != null, Is.True);
            Assert.That(stockWindow != null, Is.False);

            var approvedOrders = new List<int>();
            var canceledOrders = new List<int>();
            var submitted = new List<(string, string, string, int)>();
            var accountActions = 0;
            var limitToggles = 0;
            tguiWindow.OnOrderApproved += order => approvedOrders.Add(order.OrderId);
            tguiWindow.OnOrderCanceled += order => canceledOrders.Add(order.OrderId);
            tguiWindow.OnOrderSubmitted += (requester, reason, product, amount) => submitted.Add((requester, reason, product, amount));
            tguiWindow.OnAccountAction += (_, _) => accountActions++;
            tguiWindow.OnToggleUnboundedLimit += () => limitToggles++;

            // Every button, by its icon or text: the request's approve and deny, tgui's Clear, and the transfer buttons.
            var buttons = new List<KsTguiButton>();
            Collect(tguiWindow, buttons);

            var approve = buttons.Single(button => button.Icon == KsTguiIcons.Check && string.IsNullOrEmpty(button.Text));
            var deny = buttons.Single(button => button.Icon == KsTguiIcons.Times && string.IsNullOrEmpty(button.Text));
            var clear = buttons.Single(button => button.Icon == KsTguiIcons.Times && !string.IsNullOrEmpty(button.Text));
            var transfer = buttons.Single(button => button.Icon == KsTguiIcons.Check && !string.IsNullOrEmpty(button.Text));
            var toggleLimit = buttons.Single(button => button.Icon == KsTguiIcons.Lock);

            Press(approve);
            Press(deny);
            Press(clear);
            Press(transfer);
            Press(toggleLimit);

            Assert.That(approvedOrders, Is.EqualTo(new List<int> { 1 }));
            Assert.That(canceledOrders, Is.EqualTo(new List<int> { 1, 1 }), "deny, then Clear denying the one pending request");
            Assert.That(accountActions, Is.EqualTo(1));
            Assert.That(limitToggles, Is.EqualTo(1));

            // The catalog: a row opens the order form and its submit raises the order.
            var rows = new List<KsTguiCargoProductRow>();
            Collect(tguiWindow, rows);
            Assert.That(rows, Is.Not.Empty, "the catalog lists the console's products");
            Press(rows[0]);

            var orderWindow = (KsTguiCargoOrderModal)typeof(KsTguiCargoConsoleWindow).GetField("_orderWindow", Any)!.GetValue(tguiWindow);
            Assert.That(orderWindow.IsOpen, "pressing a product opens the form");

            var submit = new List<KsTguiButton>();
            Collect(orderWindow, submit);
            Press(submit.Single(button => button.Icon == KsTguiIcons.Check));
            Assert.That(submitted, Has.Count.EqualTo(1));
            Assert.That(submitted[0].Item4, Is.EqualTo(1));
            Assert.That(products.Select(id => (string)id), Does.Contain(submitted[0].Item3));

            bui.Dispose();
        });
    }

    [Test]
    public async Task CheckoutListsWhatWaitsForPickupAndTabsDrawAttention()
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, true);
        await Pair.RunTicksSync(2);

        CargoOrderConsoleBoundUserInterface bui = null;
        List<ProtoId<CargoProductPrototype>> products = null;
        ProtoId<CargoAccountPrototype> account = default;
        EntityUid console = default;
        NetEntity stationNet = default;
        await Client.WaitPost(() =>
        {
            var entityManager = Client.EntMan;
            console = entityManager.SpawnEntity(ConsolePrototype, new MapCoordinates(0f, 0f, MapId.Nullspace));
            var station = entityManager.SpawnEntity(null, new MapCoordinates(0f, 0f, MapId.Nullspace));
            entityManager.AddComponent<StationBankAccountComponent>(station);
            stationNet = entityManager.GetNetEntity(station);

            var allowed = entityManager.GetComponent<CargoOrderConsoleComponent>(console).AllowedGroups;
            products = Client.ProtoMan.EnumeratePrototypes<CargoProductPrototype>()
                .Where(product => allowed.Contains(product.Group))
                .Take(2)
                .Select(product => new ProtoId<CargoProductPrototype>(product.ID))
                .ToList();
            account = entityManager.GetComponent<CargoOrderConsoleComponent>(console).Account;

            bui = new CargoOrderConsoleBoundUserInterface(console, CargoConsoleUiKey.Orders);
            typeof(BoundUserInterface).GetMethod("Open", Any)!.Invoke(bui, null);
        });

        var pending = new CargoOrderData(1, products[0], 1, "Requester", "Because", account);
        var waiting = new List<KsCargoAwaitingOrder>
        {
            new(2, products[0], "Orderer", "Approver", account, KsCargoDeliveryPoint.TradeStation, 2, 0),
            new(3, products[1], "Other", null, account, KsCargoDeliveryPoint.Telepad, 1, 2),
        };

        await Client.WaitPost(() => typeof(BoundUserInterface).GetMethod("UpdateState", Any)!.Invoke(bui,
            [new CargoConsoleInterfaceState("Cargo", 0, 6, stationNet, [pending], products) { KsAwaiting = waiting }]));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var window = (KsTguiCargoConsoleWindow)typeof(CargoOrderConsoleBoundUserInterface).GetField("_ksTguiMenu", Any)!.GetValue(bui);
            var requestsTab = (KsTguiTabItem)typeof(KsTguiCargoConsoleWindow).GetField("_requestsTab", Any)!.GetValue(window);
            var checkoutTab = (KsTguiTabItem)typeof(KsTguiCargoConsoleWindow).GetField("_checkoutTab", Any)!.GetValue(window);
            var catalogTab = (KsTguiTabItem)requestsTab.Parent.GetChild(0);
            requestsTab.SettleAnimations();
            checkoutTab.SettleAnimations();
            catalogTab.SettleAnimations();

            var yellow = KsTguiColors.Bright(KsTguiColor.Yellow);
            Assert.That(requestsTab.Attention && checkoutTab.Attention, "Both tabs have something waiting.");
            Assert.That(requestsTab.CurrentTextColor, Is.EqualTo(yellow), "An unselected tab with attention has yellow text.");
            Assert.That(checkoutTab.CurrentTextColor, Is.EqualTo(yellow));
            Assert.That(catalogTab.CurrentTextColor, Is.Not.EqualTo(yellow), "A plain unselected tab is not yellow.");
            Assert.That(checkoutTab.Count, Is.EqualTo("5"), "Two on a pallet, one on a telepad and two queued.");

            // Select Checkout: the text and the indicator are yellow.
            requestsTab.Selected = false;
            checkoutTab.Selected = true;
            checkoutTab.SettleAnimations();
            ((Control)window).Visible = true;
            ((BaseButton)checkoutTab).Pressed = false;
            Assert.That(checkoutTab.CurrentTextColor, Is.EqualTo(yellow));
            Assert.That(checkoutTab.IndicatorProgress, Is.GreaterThan(0f));

            var labels = new List<Label>();
            Collect(window, labels);
            var texts = labels.Select(label => label.Text).ToList();
            Assert.That(texts, Does.Contain(Loc.GetString("ks-tgui-cargo-where-trade-station")));
            Assert.That(texts, Does.Contain(Loc.GetString("ks-tgui-cargo-where-queued",
                ("where", Loc.GetString("ks-tgui-cargo-where-telepad")), ("count", 2))));
            Assert.That(texts, Does.Contain("#2").And.Contain("#3"));
            Assert.That(texts, Does.Not.Contain(Loc.GetString("ks-tgui-cargo-empty-checkout")));
        });

        // Nothing waiting and nothing pending: no attention, and the notice shows.
        await Client.WaitPost(() => typeof(BoundUserInterface).GetMethod("UpdateState", Any)!.Invoke(bui,
            [new CargoConsoleInterfaceState("Cargo", 0, 6, stationNet, [], products)]));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var window = (KsTguiCargoConsoleWindow)typeof(CargoOrderConsoleBoundUserInterface).GetField("_ksTguiMenu", Any)!.GetValue(bui);
            var requestsTab = (KsTguiTabItem)typeof(KsTguiCargoConsoleWindow).GetField("_requestsTab", Any)!.GetValue(window);
            var checkoutTab = (KsTguiTabItem)typeof(KsTguiCargoConsoleWindow).GetField("_checkoutTab", Any)!.GetValue(window);
            requestsTab.SettleAnimations();
            checkoutTab.SettleAnimations();

            Assert.That(requestsTab.Attention || checkoutTab.Attention, Is.False);
            Assert.That(requestsTab.CurrentTextColor, Is.Not.EqualTo(KsTguiColors.Bright(KsTguiColor.Yellow)));

            var notices = new List<KsTguiNoticeBox>();
            Collect(window, notices);
            Assert.That(notices.Select(notice => notice.Text), Does.Contain(Loc.GetString("ks-tgui-cargo-empty-checkout")));
            bui.Dispose();
        });
    }

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestCargoConsoleSlips
  components:
  - type: CargoOrderConsole
    mode: PrintSlip

- type: entity
  id: KsTestCargoConsoleSender
  components:
  - type: CargoOrderConsole
    mode: SendToPrimary

- type: entity
  id: KsTestCargoConsoleDirect
  components:
  - type: CargoOrderConsole
    baseTransferLimit: 0.25
    allowedGroups: [ market ]

- type: entity
  id: KsTestCargoStation
  components:
  - type: StationBankAccount
    accounts:
      Cargo: 1000
      Medical: 50
      Science: 50
";

    private readonly EntProtoId _slipConsole = "KsTestCargoConsoleSlips";
    private readonly EntProtoId _senderConsole = "KsTestCargoConsoleSender";
    private readonly EntProtoId _directConsole = "KsTestCargoConsoleDirect";
    private readonly EntProtoId _bankStation = "KsTestCargoStation";

    private (KsTguiCargoConsoleWindow Window, EntityUid Station, CargoOrderConsoleComponent Console) MakeWindow(EntProtoId consoleId)
    {
        var console = Client.EntMan.SpawnEntity(consoleId, new MapCoordinates(0f, 0f, MapId.Nullspace));
        var station = Client.EntMan.SpawnEntity(_bankStation, new MapCoordinates(0f, 0f, MapId.Nullspace));
        var window = new KsTguiCargoConsoleWindow(console, Client.EntMan, Client.ProtoMan, Client.System<SpriteSystem>(), "Requester");
        return (window, station, Client.EntMan.GetComponent<CargoOrderConsoleComponent>(console));
    }

    private static List<string> Texts(KsTguiCargoConsoleWindow window)
    {
        var labels = new List<Label>();
        Collect(window, labels);
        return labels.Select(label => label.Text).ToList();
    }

    /// <summary>
    ///     A request's row says what was ordered, by whom, why and for how much, and can only be approved by a console that
    ///         approves, while the shuttle has room.
    /// </summary>
    [Test]
    public async Task ARequestRowShowsTheOrderAndWhoCanApproveIt()
    {
        await Client.WaitAssertion(() =>
        {
            var product = Client.ProtoMan.EnumeratePrototypes<CargoProductPrototype>().First(product => product.Cost > 0);

            foreach (var (consoleId, count, approves, enabled) in new[]
                     {
                         (_directConsole, 3, true, true),
                         (_directConsole, 6, true, false),
                         (_senderConsole, 3, false, false),
                     })
            {
                var (window, station, console) = MakeWindow(consoleId);
                List<CargoOrderData> orders =
                [
                    new(11, product.ID, 2, "Somebody", "Because", console.Account),
                    new(12, product.ID, 1, "", "", console.Account),
                    new(13, product.ID, 1, "Approved", "", console.Account) { Approved = true },
                ];
                window.UpdateState(new CargoConsoleInterfaceState("Cargo", count, 6, NetEntity.Invalid, orders, []), station);

                var texts = Texts(window);
                Assert.That(texts, Does.Contain("#11").And.Contain("#12").And.Not.Contain("#13"));
                Assert.That(texts, Does.Contain($"{product.Name} x2").And.Contain("Somebody"));
                Assert.That(texts, Does.Contain(Loc.GetString("cargo-console-menu-points-amount", ("amount", product.Cost * 2))));
                Assert.That(texts, Does.Contain(Loc.GetString("cargo-console-menu-order-row-alerts-requester-unknown")));
                Assert.That(texts, Does.Contain(Loc.GetString(Client.ProtoMan.Index(console.Account).Code)));

                var reasons = new List<RichTextLabel>();
                Collect(window, reasons);
                Assert.That(reasons.Select(label => label.Text), Does.Contain("Because"));
                Assert.That(reasons.Select(label => label.Text), Does.Contain(Loc.GetString("cargo-console-menu-order-row-alerts-reason-absent")));

                var buttons = new List<KsTguiButton>();
                Collect(window, buttons);
                var approve = buttons.Where(button => button.Icon == KsTguiIcons.Check && string.IsNullOrEmpty(button.Text)).ToList();
                var deny = buttons.Where(button => button.Icon == KsTguiIcons.Times && string.IsNullOrEmpty(button.Text)).ToList();
                Assert.That(approve, Has.Count.EqualTo(approves ? 2 : 0));
                Assert.That(approve.Select(button => button.Disabled), Is.All.EqualTo(!enabled), "A full shuttle takes no more orders.");
                Assert.That(deny, Has.Count.EqualTo(2));
                window.Dispose();
            }
        });
    }

    /// <summary>
    ///     The transfer page: the limit follows the balance, the amount can't pass it, and the picked account stays picked
    ///         when a state builds the list again.
    /// </summary>
    [Test]
    public async Task TransfersKeepToTheLimitAndThePickedAccount()
    {
        await Client.WaitAssertion(() =>
        {
            var (window, station, console) = MakeWindow(_directConsole);
            var state = new CargoConsoleInterfaceState("Cargo", 0, 6, NetEntity.Invalid, [], []);
            window.UpdateState(state, station);
            var limit = (int)(1000 * console.TransferLimit);

            var actions = new List<(ProtoId<CargoAccountPrototype>? Account, int Amount)>();
            window.OnAccountAction += (account, amount) => actions.Add((account, amount));

            var options = new List<OptionButton>();
            Collect(window, options);
            var accounts = options.Single();
            var inputs = new List<KsTguiNumberInput>();
            Collect(window, inputs);
            var amount = inputs.Single();
            var buttons = new List<KsTguiButton>();
            Collect(window, buttons);
            var transfer = buttons.Single(button => button.Icon == KsTguiIcons.Check && !string.IsNullOrEmpty(button.Text));

            Frame(window);
            Assert.That(Texts(window), Does.Contain(Loc.GetString("ks-tgui-cargo-transfer-limit-value", ("limit", limit))));
            Assert.That(amount.MaxValue, Is.EqualTo((float)limit));
            Assert.That(transfer.Disabled, Is.False);

            Press(transfer);
            Assert.That(actions[^1].Account, Is.Null, "The first choice is a withdrawal.");

            Assert.That(accounts.ItemCount, Is.EqualTo(3), "A withdrawal, and every account but the console's own.");
            accounts.SelectId(2);
            var picked = (ProtoId<CargoAccountPrototype>?)accounts.SelectedMetadata;
            window.UpdateState(state, station);
            Assert.That(accounts.SelectedId, Is.EqualTo(2));
            amount.SetValue(20f);
            Press(transfer);
            Assert.That(actions[^1], Is.EqualTo((picked, 20)));

            amount.SetValue(0f);
            Frame(window);
            Assert.That(transfer.Disabled, Is.True, "Nothing to transfer.");
            window.Dispose();
        });
    }

    /// <summary>
    ///     A console that only prints slips has no requests and no checkout, and leaves such a page when it is on one.
    /// </summary>
    [Test]
    public async Task ASlipPrinterHasNoRequestsOrCheckout()
    {
        await Client.WaitAssertion(() =>
        {
            var (window, station, _) = MakeWindow(_slipConsole);
            window.UpdateState(new CargoConsoleInterfaceState("Cargo", 0, 6, NetEntity.Invalid, [], []), station);

            var tabs = new List<KsTguiTabItem>();
            Collect(window, tabs);
            PressTab(tabs[1]);
            Assert.That(tabs[1].Selected, Is.True, "precondition: on the requests page");

            Frame(window);
            Assert.That(tabs.Take(4).Select(tab => tab.Visible), Is.EqualTo(new[] { true, false, false, true }));
            Assert.That(tabs[0].Selected, Is.True);
            Assert.That(tabs[1].Selected, Is.False);
            window.Dispose();
        });
    }

    /// <summary>
    ///     The catalog lists a category at a time and keeps the picked one over a new state. A search looks through all of them,
    ///         and picking a category ends it.
    /// </summary>
    [Test]
    public async Task TheCatalogFiltersByCategoryOrSearch()
    {
        await Client.WaitAssertion(() =>
        {
            var (window, station, console) = MakeWindow(_directConsole);
            var allowed = console.AllowedGroups;
            var categories = Client.ProtoMan.EnumeratePrototypes<CargoProductPrototype>()
                .Where(product => allowed.Contains(product.Group))
                .GroupBy(product => Loc.GetString(product.Category))
                .OrderBy(category => category.Key)
                .Take(2)
                .ToList();
            var first = categories[0].DistinctBy(product => product.Name).Take(2).ToList();
            var second = categories[1].Where(product => first.All(other => other.Name != product.Name)).Take(1).ToList();
            var all = first.Concat(second).ToList();
            var refused = Client.ProtoMan.EnumeratePrototypes<CargoProductPrototype>().First(product => !allowed.Contains(product.Group));
            var ids = all.Append(refused).Select(product => new ProtoId<CargoProductPrototype>(product.ID)).ToList();
            var state = new CargoConsoleInterfaceState("Cargo", 0, 6, NetEntity.Invalid, [], ids);
            window.UpdateState(state, station);

            IEnumerable<string> Shown()
            {
                var rows = new List<KsTguiCargoProductRow>();
                Collect(window, rows);
                return rows.Select(row => row.Product.ID);
            }

            List<KsTguiTabItem> CategoryTabs()
            {
                var tabs = new List<KsTguiTabItem>();
                Collect(window, tabs);
                return tabs.Skip(4).ToList(); // the pages come first
            }

            Assert.That(CategoryTabs().Select(tab => tab.Count), Is.EqualTo(new[] { all.Count, first.Count, 1 }.Select(count => count.ToString())));
            Assert.That(Shown(), Is.EquivalentTo(all.Select(product => product.ID)));

            PressTab(CategoryTabs()[2]);
            Assert.That(Shown(), Is.EqualTo(second.Select(product => product.ID)));

            window.UpdateState(state, station);
            Assert.That(CategoryTabs()[2].Selected, Is.True, "A new state keeps the category.");
            Assert.That(Shown(), Is.EqualTo(second.Select(product => product.ID)));

            var searches = new List<KsTguiSearchBar>();
            Collect(window, searches);
            searches.Single().Input.SetText(first[0].Name.ToUpperInvariant(), invokeEvent: true);
            Assert.That(Shown(), Does.Contain(first[0].ID), "A search is not held to the category.");
            Assert.That(Shown(), Does.Not.Contain(refused.ID));

            PressTab(CategoryTabs()[0]);
            Assert.That(searches.Single().Input.Text, Is.Empty);
            Assert.That(Shown(), Is.EquivalentTo(all.Select(product => product.ID)));
            window.Dispose();
        });
    }

    private static void PressTab(KsTguiTabItem tab)
    {
        var press = typeof(BaseButton).GetField("OnPressed", Any)!;
        ((System.Delegate)press.GetValue(tab))!.DynamicInvoke([new BaseButton.ButtonEventArgs(tab, null)]);
    }

    private static void Frame(Control control)
    {
        typeof(Control).GetMethod("FrameUpdate", Any)!.Invoke(control, [new FrameEventArgs(0.1f)]);
    }

    private static void Press(BaseButton button)
    {
        var press = typeof(BaseButton).GetField("OnPressed", Any)!;
        ((System.Delegate)press.GetValue(button))!.DynamicInvoke([null]);
    }

    private static void Collect<T>(Control control, List<T> found) where T : Control
    {
        foreach (var child in control.Children)
        {
            // The order form is a modal inside the window; its own buttons are looked at from the form.
            if (child is KsTguiModal)
                continue;

            if (child is T match)
                found.Add(match);
            Collect(child, found);
        }
    }
}
