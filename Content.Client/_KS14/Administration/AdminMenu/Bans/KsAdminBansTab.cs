using System.Linq;
using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Administration.UI.BanList;
using Content.Shared._KS14.Administration.AdminMenu;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Administration.AdminMenu.Bans;

/// <summary>
///     The Bans page of the F7 menu: every server ban, newest first, a page at a time, with search, a status filter and a
///         filter to one account. A pardon is asked of the server, which answers with the page as it is after.
/// </summary>
public sealed partial class KsAdminBansTab : Control
{
    /// <summary>
    ///     How long the search waits for a pause in typing before it asks.
    /// </summary>
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(300);

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private IClipboardManager _clipboardManager = default!;

    private readonly KsTguiSearchBar _search;
    private readonly Dictionary<KsAdminBanStatusFilter, KsTguiButton> _statusButtons = new();
    private readonly KsTguiButton _userChip;
    private readonly BoxContainer _headerHost;
    private readonly BoxContainer _rows;
    private readonly KsTguiNoticeBox _empty;
    private readonly KsTguiNoticeBox _pardonNotice;
    private readonly KsTguiButton _previous;
    private readonly KsTguiButton _next;
    private readonly Label _pageLabel;
    private readonly KsTguiModal _reasonModal;
    private readonly BoxContainer _reasonBody;

    private KsAdminBanStatusFilter _status = KsAdminBanStatusFilter.All;
    private NetUserId? _userId;
    private int _page;
    private int _pages = 1;
    private TimeSpan? _sendAt;
    private bool _subscribed;
    private BanListIdsPopup? _idsPopup;

    /// <summary>
    ///     The header and the rows, which tests read.
    /// </summary>
    public KsAdminBansHeader Header { get; }
    public IEnumerable<KsAdminBanRow> Rows => _rows.Children.OfType<KsAdminBanRow>();

    public KsAdminBansTab()
    {
        IoCManager.InjectDependencies(this);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
            Margin = new Thickness(6),
        };
        AddChild(root);

        _search = new KsTguiSearchBar { PlaceHolder = Loc.GetString("ks-admin-menu-bans-search") };
        _search.Input.OnTextChanged += _ =>
        {
            _page = 0;
            _sendAt = _gameTiming.RealTime + SearchDelay;
        };
        _search.Input.OnTextEntered += _ => Reload(resetPage: true);

        var refresh = new KsTguiButton { Icon = KsTguiIcons.Sync, ToolTip = Loc.GetString("ks-admin-menu-bans-refresh") };
        refresh.OnPressed += _ => Reload(resetPage: false);

        _userChip = new KsTguiButton { Icon = KsTguiIcons.Times, Visible = false, ToolTip = Loc.GetString("ks-admin-menu-bans-user-clear") };
        _userChip.OnPressed += _ => ClearUser();

        var toolbar = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        toolbar.AddChild(_search);
        toolbar.AddChild(_userChip);
        foreach (var (status, titleId) in new (KsAdminBanStatusFilter, LocId)[]
                 {
                     (KsAdminBanStatusFilter.All, "ks-admin-menu-bans-status-all"),
                     (KsAdminBanStatusFilter.Active, "ks-admin-menu-bans-status-active"),
                     (KsAdminBanStatusFilter.Expired, "ks-admin-menu-bans-status-expired"),
                     (KsAdminBanStatusFilter.Pardoned, "ks-admin-menu-bans-status-pardoned"),
                 })
        {
            var button = new KsTguiButton { Text = Loc.GetString(titleId), Selected = status == _status };
            var captured = status;
            button.OnPressed += _ => SetStatus(captured);
            _statusButtons[status] = button;
            toolbar.AddChild(button);
        }

        toolbar.AddChild(refresh);
        root.AddChild(toolbar);

        _headerHost = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        Header = new KsAdminBansHeader();
        _headerHost.AddChild(Header);
        root.AddChild(_headerHost);

        _rows = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        _pardonNotice = new KsTguiNoticeBox { NoticeColor = KsTguiNoticeColor.Danger, Visible = false };
        root.AddChild(_pardonNotice);
        _empty = new KsTguiNoticeBox { Text = Loc.GetString("ks-admin-menu-bans-empty"), NoticeColor = KsTguiNoticeColor.Info, Visible = false };
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        list.AddChild(_rows);
        list.AddChild(_empty);
        root.AddChild(new KsTguiScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false, Children = { list } });

        _previous = new KsTguiButton { Icon = KsTguiIcons.AngleLeft, ToolTip = Loc.GetString("ks-admin-menu-bans-previous") };
        _previous.OnPressed += _ => GoToPage(_page - 1);
        _next = new KsTguiButton { Icon = KsTguiIcons.AngleRight, ToolTip = Loc.GetString("ks-admin-menu-bans-next") };
        _next.OnPressed += _ => GoToPage(_page + 1);
        _pageLabel = new Label { HorizontalExpand = true, Align = Label.AlignMode.Center };
        var footer = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        footer.AddChild(_previous);
        footer.AddChild(_pageLabel);
        footer.AddChild(_next);
        root.AddChild(footer);

        // The reason viewer covers the page, as tgui's Modal covers its window.
        _reasonBody = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6, MaxWidth = 520 };
        _reasonModal = new KsTguiModal { Body = _reasonBody };
        AddChild(_reasonModal);

        UpdateFooter();
    }

    /// <summary>
    ///     Shows only the bans on one account, as the Players page's link does. The search is left as it was.
    /// </summary>
    public void FilterByUser(NetUserId userId, string name)
    {
        _userId = userId;
        _userChip.Text = Loc.GetString("ks-admin-menu-bans-user-chip", ("player", name));
        _userChip.Visible = true;
        Reload(resetPage: true);
    }

    private void ClearUser()
    {
        _userId = null;
        _userChip.Visible = false;
        Reload(resetPage: true);
    }

    private void SetStatus(KsAdminBanStatusFilter status)
    {
        _status = status;
        foreach (var (candidate, button) in _statusButtons)
            button.Selected = candidate == status;

        Reload(resetPage: true);
    }

    private void GoToPage(int page)
    {
        _page = Math.Clamp(page, 0, _pages - 1);
        Reload(resetPage: false);
    }

    /// <summary>
    ///     Asks the server for the page the controls say. The system is looked up now and not kept: the entity world is
    ///         replaced on reconnect.
    /// </summary>
    public void Reload(bool resetPage)
    {
        if (resetPage)
            _page = 0;

        SendWhenAllowed();
    }

    private void SendWhenAllowed()
    {
        _sendAt = null;
        if (_entityManager.TrySystem<KsAdminMenuSystem>(out var system))
            system.RequestBans(CurrentQuery());
    }

    /// <summary>
    ///     What the controls say to read.
    /// </summary>
    private KsAdminBanQueryParams CurrentQuery()
    {
        var search = string.IsNullOrWhiteSpace(_search.Input.Text) ? null : _search.Input.Text;
        return new KsAdminBanQueryParams(search, _userId, _status, _page);
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);

        if (newVisible && VisibleInTree)
            Subscribe();
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();

        if (Visible)
            Subscribe();
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        Unsubscribe();
    }

    private void Subscribe()
    {
        if (!_subscribed && _entityManager.TrySystem<KsAdminMenuSystem>(out var system))
        {
            system.BansUpdated += OnBansUpdated;
            system.PardonAnswered += OnPardonAnswered;
            _subscribed = true;
        }

        Reload(resetPage: false);
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
            return;

        _subscribed = false;
        if (!_entityManager.TrySystem<KsAdminMenuSystem>(out var system))
            return;

        system.BansUpdated -= OnBansUpdated;
        system.PardonAnswered -= OnPardonAnswered;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            Unsubscribe();
            _idsPopup?.Close();
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_sendAt is { } at && _gameTiming.RealTime >= at)
            SendWhenAllowed();
    }

    private void OnBansUpdated()
    {
        if (!_entityManager.TrySystem<KsAdminMenuSystem>(out var system) || system.LastBans is not { } answer)
            return;

        _page = answer.Page;
        _pages = Math.Max((answer.TotalCount + answer.PageSize - 1) / Math.Max(answer.PageSize, 1), 1);

        _rows.RemoveAllChildren();
        var index = 0;
        foreach (var entry in answer.Bans)
        {
            var striped = index++ % 2 == 0;
            var row = new KsAdminBanRow(entry, striped, KsAdminMenuTable.Background(striped));
            row.ReasonRequested += ShowReason;
            row.IdsRequested += ShowIds;
            row.PardonConfirmed += OnPardonConfirmed;
            _rows.AddChild(row);
        }

        _empty.Visible = answer.Bans.Count == 0;
        UpdateFooter(answer.TotalCount);
    }

    private void OnPardonConfirmed(int banId)
    {
        _pardonNotice.Visible = false;
        if (_entityManager.TrySystem<KsAdminMenuSystem>(out var system))
            system.RequestPardon(banId);
    }

    /// <summary>
    ///     Reads the list again, and says so when a pardon did nothing, which the admin would otherwise see as an unchanged list.
    /// </summary>
    private void OnPardonAnswered(KsAdminMenuPardonResultEvent answer)
    {
        LocId? message = answer.Result switch
        {
            KsAdminMenuPardonResult.NotFound => "ks-admin-menu-bans-pardon-not-found",
            KsAdminMenuPardonResult.AlreadyPardoned => "ks-admin-menu-bans-pardon-already",
            KsAdminMenuPardonResult.Failed => "ks-admin-menu-bans-pardon-failed",
            _ => null,
        };

        _pardonNotice.Visible = message != null;
        if (message is { } id)
            _pardonNotice.Text = Loc.GetString(id);

        Reload(resetPage: false);
    }

    private void UpdateFooter(int total = 0)
    {
        _pageLabel.Text = Loc.GetString("ks-admin-menu-bans-page", ("page", _page + 1), ("pages", _pages), ("total", total));
        _previous.Disabled = _page <= 0;
        _next.Disabled = _page >= _pages - 1;
    }

    private void ShowReason(KsAdminMenuBanEntry entry)
    {
        var ban = entry.Ban;
        _reasonBody.RemoveAllChildren();
        _reasonBody.AddChild(new Label { Text = Loc.GetString("ks-admin-menu-bans-reason-title", ("id", ban.Id ?? 0)) });

        var details = new KsTguiLabeledList();
        details.AddItem(Loc.GetString("ks-admin-menu-bans-admin"), ban.BanningAdminName ?? Loc.GetString("ks-admin-menu-bans-no-admin"));
        details.AddItem(Loc.GetString("ks-admin-menu-bans-banned"), KsAdminBanRow.FormatDate(ban.BanTime));
        details.AddItem(Loc.GetString("ks-admin-menu-bans-expires"),
            ban.ExpirationTime is { } expiry ? KsAdminBanRow.FormatDate(expiry) : Loc.GetString("ks-admin-menu-bans-permanent"));
        _reasonBody.AddChild(details);

        // Player text: unformatted, so nothing in it is read as markup.
        var reason = new RichTextLabel { MaxWidth = 480 };
        reason.SetMessage(FormattedMessage.FromUnformatted(ban.Reason));
        _reasonBody.AddChild(reason);

        var copy = new KsTguiButton { Icon = KsTguiIcons.Copy, Text = Loc.GetString("ks-admin-menu-bans-reason-copy") };
        copy.OnPressed += _ => _clipboardManager.SetText(ban.Reason);
        var close = new KsTguiButton { Icon = KsTguiIcons.Times, Text = Loc.GetString("ks-admin-menu-bans-reason-close") };
        close.OnPressed += _ => _reasonModal.Close();
        var buttons = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        buttons.AddChild(copy);
        buttons.AddChild(close);
        _reasonBody.AddChild(buttons);

        _reasonModal.Open();
    }

    /// <summary>
    ///     Whether the reason viewer is open, for tests.
    /// </summary>
    public bool ReasonOpen => _reasonModal.IsOpen;

    // The text is composed here, as the stock ban list window composes it, so that window stays as upstream has it.
    private void ShowIds(KsAdminMenuBanEntry entry)
    {
        _idsPopup?.Close();

        var ban = entry.Ban;
        var id = ban.Id == null ? string.Empty : Loc.GetString("ban-list-id", ("id", ban.Id.Value));
        var ip = ban.Addresses.Length == 0
            ? string.Empty
            : Loc.GetString("ban-list-ip", ("ip", string.Join(',', ban.Addresses.Select(a => a.address))));
        var hwid = ban.HWIds.Length == 0 ? string.Empty : Loc.GetString("ban-list-hwid", ("hwid", string.Join(',', ban.HWIds)));
        var guid = ban.UserIds.Length == 0
            ? string.Empty
            : Loc.GetString("ban-list-guid", ("guid", string.Join(',', ban.UserIds)));

        _idsPopup = new BanListIdsPopup(id, ip, hwid, guid);
        _idsPopup.Open(UIBox2.FromDimensions(_userInterfaceManager.MousePositionScaled.Position, new Vector2(1, 1)));
    }
}
