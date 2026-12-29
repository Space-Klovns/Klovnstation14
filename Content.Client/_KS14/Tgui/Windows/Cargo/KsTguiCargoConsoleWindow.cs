using System.Linq;
using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared._KS14.Cargo;
using Content.Client.Cargo.Systems;
using Content.Client.UserInterface.Controls;
using Content.Shared.Cargo.BUI;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Cargo;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Windows.Cargo;

/// <summary>
///     The cargo request console laid out after tgui's Cargo.tsx: a status section, tabs for the catalog (category sidebar,
///         search), the requests with approve and deny, and the checkout. tgui's Help tab has no counterpart; its place
///         holds the account transfers the stock console has under "Transfers".
/// </summary>
/// <remarks>
///     tgui puts an item in a cart and confirms it. Here the catalog asks for an order (requester, reason, amount) that
///         becomes a request, a request is approved or denied, and approved orders wait for the shuttle in the checkout.
///         tg's loan and shuttle send buttons have no equivalent: the telepad needs no button.
/// </remarks>
public sealed partial class KsTguiCargoConsoleWindow : FancyWindow
{
    private enum Page : byte
    {
        Catalog,
        Requests,
        Checkout,
        Funds,
    }

    [Dependency] private IGameTiming _timing = default!;

    private readonly IPrototypeManager _protoManager;
    private readonly CargoSystem _cargoSystem;
    private readonly SpriteSystem _spriteSystem;
    private readonly EntityUid _owner;

    private readonly EntityQuery<CargoOrderConsoleComponent> _orderConsoleQuery;
    private readonly EntityQuery<StationBankAccountComponent> _bankQuery;

    private EntityUid? _station;
    private Page _page;
    private int _orderCount;
    private List<CargoOrderData> _orders = new();
    private List<KsCargoAwaitingOrder> _awaiting = new();

    private readonly KsTguiAnimatedNumber _balanceLabel = new()
    {
        FontColorOverride = KsTguiCargoColors.Gold,
        Format = points => Loc.GetString("cargo-console-menu-points-amount", ("amount", (int)MathF.Round(points))),
        Value = 0f,
    };
    private readonly KsTguiLabeledListItem _capacityItem = new() { Label = Loc.GetString("ks-tgui-cargo-capacity"), Text = "0/0" };

    private readonly KsTguiSection _tabsSection = new();
    private readonly KsTguiTabs _pageTabs = new() { Fluid = true, Margin = new Thickness(-1f) };
    private readonly KsTguiTabItem _requestsTab;
    private readonly KsTguiTabItem _checkoutTab;
    private readonly KsTguiButton _clearButton = new()
    {
        Text = Loc.GetString("ks-tgui-cargo-clear"),
        Icon = KsTguiIcons.Times,
        Color = KsTguiColor.Transparent,
        Compact = true,
        Visible = false,
    };

    private readonly BoxContainer _requestsBox = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private readonly BoxContainer _checkoutBox = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };

    private readonly KsTguiCargoCatalogPage _catalogPage;
    private readonly BoxContainer _requestsPage;
    private readonly BoxContainer _checkoutPage;
    private readonly KsTguiCargoFundsPage _fundsPage;
    private readonly KsTguiCargoOrderModal _orderWindow = new();

    /// <summary>
    ///     Requester, reason, product and amount of an order the player filled in.
    /// </summary>
    public event Action<string, string, ProtoId<CargoProductPrototype>, int>? OnOrderSubmitted;

    public event Action<CargoOrderData>? OnOrderApproved;
    public event Action<CargoOrderData>? OnOrderCanceled;
    public event Action<ProtoId<CargoAccountPrototype>?, int>? OnAccountAction;
    public event Action? OnToggleUnboundedLimit;

    public KsTguiCargoConsoleWindow(
        EntityUid owner,
        IEntityManager entityManager,
        IPrototypeManager protoManager,
        SpriteSystem spriteSystem,
        string defaultRequester)
    {
        IoCManager.InjectDependencies(this);
        _protoManager = protoManager;
        _cargoSystem = entityManager.System<CargoSystem>();
        _spriteSystem = spriteSystem;
        _owner = owner;

        _orderConsoleQuery = entityManager.GetEntityQuery<CargoOrderConsoleComponent>();
        _bankQuery = entityManager.GetEntityQuery<StationBankAccountComponent>();

        Title = entityManager.GetComponent<MetaDataComponent>(owner).EntityName;
        SetSize = new Vector2(800f, 700f);
        MinSize = new Vector2(600f, 500f);

        _pageTabs.AddTab(Loc.GetString("ks-tgui-cargo-tab-catalog"), KsTguiIcons.List, selected: true);
        _requestsTab = _pageTabs.AddTab(Loc.GetString("ks-tgui-cargo-tab-requests"), KsTguiIcons.Envelope);
        _checkoutTab = _pageTabs.AddTab(Loc.GetString("ks-tgui-cargo-tab-checkout"), KsTguiIcons.Cart);
        _pageTabs.AddTab(Loc.GetString("cargo-console-menu-tab-title-funds"), KsTguiIcons.Coins);
        _tabsSection.Buttons = _clearButton;
        _tabsSection.AddChild(_pageTabs);

        _catalogPage = new KsTguiCargoCatalogPage(owner, entityManager, protoManager, spriteSystem);
        _requestsPage = MakePage(_requestsBox);
        _checkoutPage = MakePage(_checkoutBox);
        _fundsPage = new KsTguiCargoFundsPage(protoManager);

        _pageTabs.OnTabSelected += _ => SelectPage((Page)_pageTabs.SelectedIndex);
        _clearButton.OnPressed += _ => ClearRequests();
        _catalogPage.OnProductPressed += (product, cost) =>
            _orderWindow.Show(product, product.Name, product.Description, cost, defaultRequester);
        _orderWindow.OnSubmitted += (requester, reason, product, amount) => OnOrderSubmitted?.Invoke(requester, reason, product, amount);
        _fundsPage.OnAccountAction += (account, amount) => OnAccountAction?.Invoke(account, amount);
        _fundsPage.OnToggleLimit += () => OnToggleUnboundedLimit?.Invoke();

        AddContents();
        SelectPage(Page.Catalog);
    }

    private void AddContents()
    {
        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
        };
        root.AddChild(MakeStatusSection());
        root.AddChild(_tabsSection);
        root.AddChild(_catalogPage);
        root.AddChild(_requestsPage);
        root.AddChild(_checkoutPage);
        root.AddChild(_fundsPage);

        // The order form is a modal over the whole window: the host stacks it on the page.
        var host = new Control();
        host.AddChild(root);
        host.AddChild(_orderWindow);
        ContentsContainer.AddChild(host);
    }

    /// <summary>
    ///     The console's account and its balance, and how full the shuttle is.
    /// </summary>
    private KsTguiSection MakeStatusSection()
    {
        var section = new KsTguiSection { Buttons = _balanceLabel };
        var list = new KsTguiLabeledList();
        var accountItem = list.AddItem(Loc.GetString("ks-tgui-cargo-account"), Loc.GetString("cargo-console-menu-account-name-none-text"));
        list.AddChild(_capacityItem);
        section.AddChild(list);

        if (_orderConsoleQuery.TryComp(_owner, out var orderConsole))
        {
            var account = _protoManager.Index(orderConsole.Account);
            section.Title = Loc.GetString(account.Name);
            accountItem.Text = Loc.GetString(account.Code);
            accountItem.TextColor = account.Color;
        }

        return section;
    }

    private static BoxContainer MakePage(Control contents)
    {
        var section = new KsTguiSection { Fill = true, Scrollable = true };
        section.AddChild(contents);

        var page = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, VerticalExpand = true };
        page.AddChild(section);
        return page;
    }

    private void SelectPage(Page page)
    {
        _page = page;
        _catalogPage.Visible = page == Page.Catalog;
        _requestsPage.Visible = page == Page.Requests;
        _checkoutPage.Visible = page == Page.Checkout;
        _fundsPage.Visible = page == Page.Funds;
        _clearButton.Visible = page == Page.Requests && HasPendingRequests();

        _tabsSection.Title = page switch
        {
            Page.Catalog => Loc.GetString("ks-tgui-cargo-tab-catalog"),
            Page.Requests => Loc.GetString("ks-tgui-cargo-tab-requests"),
            Page.Checkout => Loc.GetString("ks-tgui-cargo-tab-checkout"),
            _ => Loc.GetString("cargo-console-menu-tab-title-funds"),
        };
    }

    private bool HasPendingRequests()
    {
        return _orders.Any(order => !order.Approved);
    }

    /// <summary>
    ///     tgui's "Clear": denies every request.
    /// </summary>
    private void ClearRequests()
    {
        foreach (var order in _orders.Where(order => !order.Approved).ToList())
            OnOrderCanceled?.Invoke(order);
    }

    /// <summary>
    ///     Takes a new state from the console: the catalogue, the orders and the shuttle's capacity.
    /// </summary>
    public void UpdateState(CargoConsoleInterfaceState state, EntityUid station)
    {
        _station = station;
        _orders = state.Orders;
        _awaiting = state.KsAwaiting;
        _orderCount = state.Count;
        _orderWindow.Capacity = state.Capacity;

        _capacityItem.Text = Loc.GetString("cargo-console-menu-order-capacity-number", ("count", state.Count), ("capacity", state.Capacity));

        _catalogPage.Populate(state.Products);
        PopulateOrders();

        if (_bankQuery.TryComp(_station, out var bank) && _orderConsoleQuery.TryComp(_owner, out var console))
            _fundsPage.PopulateActions(bank, console);
    }

    private void PopulateOrders()
    {
        var pending = _orders.Where(order => !order.Approved && _protoManager.HasIndex(order.Product)).ToList();
        var awaiting = _awaiting.Where(order => _protoManager.HasIndex(order.Product)).ToList();

        _requestsTab.Count = pending.Count > 0 ? pending.Count.ToString() : null;
        _requestsTab.Attention = pending.Count > 0;
        var itemCount = awaiting.Sum(order => order.Total);
        _checkoutTab.Count = itemCount > 0 ? itemCount.ToString() : null;
        _checkoutTab.Attention = itemCount > 0;
        _clearButton.Visible = _page == Page.Requests && pending.Count > 0;

        BuildRequests(pending);
        BuildCheckout(awaiting);
    }

    private void BuildRequests(List<CargoOrderData> orders)
    {
        _requestsBox.RemoveAllChildren();

        if (orders.Count == 0)
        {
            _requestsBox.AddChild(new KsTguiNoticeBox
            {
                Text = Loc.GetString("ks-tgui-cargo-no-requests"),
                NoticeColor = KsTguiNoticeColor.Success,
            });
            return;
        }

        var orderConsole = _orderConsoleQuery.CompOrNull(_owner);
        var canApprove = orderConsole != null && orderConsole.Mode != CargoOrderConsoleMode.SendToPrimary;

        var table = new KsTguiCargoOrderTable(_protoManager, _spriteSystem, "ks-tgui-cargo-column-reason", "ks-tgui-cargo-column-actions");
        foreach (var order in orders)
        {
            var reasonMessage = new FormattedMessage();
            reasonMessage.AddText(!string.IsNullOrEmpty(order.Reason)
                ? order.Reason
                : Loc.GetString("cargo-console-menu-order-row-alerts-reason-absent"));
            var reason = new RichTextLabel { HorizontalExpand = true, Modulate = XColor.LightGray };
            reason.SetMessage(reasonMessage);

            table.AddOrder(order.OrderId, order.Product, order.OrderQuantity, order.Requester, order.Account, reason, MakeRequestActions(order, canApprove));
        }

        _requestsBox.AddChild(table);
    }

    private BoxContainer MakeRequestActions(CargoOrderData order, bool canApprove)
    {
        var actions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 2 };
        if (canApprove)
        {
            var approve = new KsTguiButton
            {
                Icon = KsTguiIcons.Check,
                Color = KsTguiColor.Good,
                Disabled = _orderCount >= _orderWindow.Capacity,
                ToolTip = Loc.GetString("cargo-console-menu-order-row-button-approve"),
            };
            approve.OnPressed += _ => OnOrderApproved?.Invoke(order);
            actions.AddChild(approve);
        }

        var deny = new KsTguiButton
        {
            Icon = KsTguiIcons.Times,
            Color = KsTguiColor.Bad,
            ToolTip = Loc.GetString("cargo-console-menu-order-row-button-cancel"),
        };
        deny.OnPressed += _ => OnOrderCanceled?.Invoke(order);
        actions.AddChild(deny);
        return actions;
    }

    /// <summary>
    ///     The goods waiting on a trade-station pallet or a telepad, and what a telepad has yet to send.
    /// </summary>
    private void BuildCheckout(List<KsCargoAwaitingOrder> awaiting)
    {
        _checkoutBox.RemoveAllChildren();

        if (awaiting.Count == 0)
        {
            _checkoutBox.AddChild(new KsTguiNoticeBox { Text = Loc.GetString("ks-tgui-cargo-empty-checkout") });
            return;
        }

        var table = new KsTguiCargoOrderTable(_protoManager, _spriteSystem, "ks-tgui-cargo-column-approver", "ks-tgui-cargo-column-where");
        foreach (var order in awaiting)
        {
            var approver = new Label
            {
                Text = string.IsNullOrEmpty(order.Approver) ? "-" : order.Approver,
                HorizontalExpand = true,
                FontColorOverride = XColor.LightGray,
            };

            var where = Loc.GetString(order.Where == KsCargoDeliveryPoint.Telepad
                ? "ks-tgui-cargo-where-telepad"
                : "ks-tgui-cargo-where-trade-station");
            if (order.Queued > 0)
                where = Loc.GetString("ks-tgui-cargo-where-queued", ("where", where), ("count", order.Queued));

            table.AddOrder(order.OrderId, order.Product, order.Total, order.Requester, order.Account, approver, new Label { Text = where });
        }

        _checkoutBox.AddChild(table);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (!_bankQuery.TryComp(_station, out var bankAccount) ||
            !_orderConsoleQuery.TryComp(_owner, out var orderConsole))
        {
            return;
        }

        var balance = _cargoSystem.GetBalanceFromAccount((_station.Value, bankAccount), orderConsole.Account);
        _balanceLabel.Value = (float)balance;
        _fundsPage.Refresh(balance, orderConsole, _timing.CurTime);

        // A slip printer has no requests to approve and no orders to wait on.
        var printSlip = orderConsole.Mode == CargoOrderConsoleMode.PrintSlip;
        _requestsTab.Visible = !printSlip;
        _checkoutTab.Visible = !printSlip;
        if (printSlip && (_page == Page.Requests || _page == Page.Checkout))
        {
            _pageTabs.Select((KsTguiTabItem)_pageTabs.GetChild(0));
            SelectPage(Page.Catalog); // Select doesn't raise OnTabSelected.
        }
    }
}
