using System.Linq;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Administration.Managers;
using Content.Client.Administration.UI.Tabs.PlayerTab;
using Content.Client.Administration.Systems;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Administration.AdminMenu.Players;

/// <summary>
///     The Players page of the F7 menu: every player the stock list shows, plus what the server adds for the admin's flags
///         (see <see cref="KsAdminMenuPlayerExtras"/>) and quick links to orbit, jump to and look into each. Written beside the
///         stock tab, not over it, so the stock tab stays as upstream has it. It exposes the member the admin UI controller
///         reaches for, <see cref="OnEntryKeyBindDown"/>, and the row data derives from the stock row's.
/// </summary>
public sealed partial class KsAdminPlayersTab : BoxContainer
{
    /// <summary>
    ///     How often the page asks the server again while it is on screen. The player list itself is live, so this is only for
    ///         what the database knows.
    /// </summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    private const string ArrowUp = "↑";
    private const string ArrowDown = "↓";

    [Dependency] private IClientAdminManager _adminManager = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    private readonly AdminSystem _adminSystem;
    private readonly Label _playerCount;
    private readonly LineEdit _search;
    private readonly KsTguiCheckboxButton _showDisconnectedButton;
    private readonly KsTguiCheckboxButton _overlayButton;
    private readonly BoxContainer _headerHost;

    private KsAdminPlayersHeader _header;
    private KsAdminPlayerColumns _columns;
    private IReadOnlyList<PlayerInfo> _players = new List<PlayerInfo>();
    private KsAdminPlayersColumn _sortColumn = KsAdminPlayersColumn.Username;
    private bool _ascending = true;
    private bool _showDisconnected;
    private TimeSpan _nextRefresh;
    private bool _subscribed;

    private AdminPlayerTabColorOption _colorSetting;
    private AdminPlayerTabRoleTypeOption _roleSetting;
    private AdminPlayerTabSymbolOption _symbolSetting;

    public event Action<GUIBoundKeyEventArgs, ListData>? OnEntryKeyBindDown;

    /// <summary>
    ///     Raised when a row asks for one player's bans. The menu shows them on its Bans page.
    /// </summary>
    public event Action<NetUserId, string>? BansRequested;

    /// <summary>
    ///     The window that lists who shares a player's connections, made when the first answer comes and reused after. It is
    ///         closed with the page.
    /// </summary>
    private KsAdminPlayerDetailsWindow? _detailsWindow;

    /// <summary>
    ///     The virtualised list of rows, reachable so tests can scroll it.
    /// </summary>
    public SearchListContainer SearchList { get; }

    /// <summary>
    ///     The optional columns the page shows, from the admin's flags when it was built.
    /// </summary>
    public KsAdminPlayerColumns Columns => _columns;

    public KsAdminPlayersTab()
    {
        IoCManager.InjectDependencies(this);

        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 4;
        Margin = new Thickness(6);

        _adminSystem = _entityManager.System<AdminSystem>();

        _playerCount = new Label { HorizontalExpand = true };
        _search = new LineEdit { HorizontalExpand = true, PlaceHolder = Loc.GetString("player-tab-filter-line-edit-placeholder") };
        var refresh = new KsTguiButton
        {
            Icon = KsTguiIcons.Sync,
            ToolTip = Loc.GetString("ks-admin-menu-players-refresh"),
        };
        refresh.OnPressed += _ => RequestExtras();
        _showDisconnectedButton = new KsTguiCheckboxButton { Text = Loc.GetString("player-tab-show-disconnected") };
        _overlayButton = new KsTguiCheckboxButton { Text = Loc.GetString("player-tab-overlay") };

        var toolbar = new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = 6,
        };
        toolbar.AddChild(_playerCount);
        toolbar.AddChild(_search);
        toolbar.AddChild(refresh);
        toolbar.AddChild(_showDisconnectedButton);
        toolbar.AddChild(_overlayButton);
        AddChild(toolbar);

        _columns = KsAdminPlayerColumnsExtensions.ColumnsFor(CurrentFlags());
        _headerHost = new BoxContainer { Orientation = LayoutOrientation.Vertical };
        _header = MakeHeader();
        AddChild(_headerHost);

        SearchList = new SearchListContainer { VerticalExpand = true, SearchBar = _search };
        SearchList.GenerateItem += GenerateRow;
        SearchList.DataFilterCondition += DataFilterCondition;
        SearchList.ItemKeyBindDown += (args, data) => OnEntryKeyBindDown?.Invoke(args, data);
        AddChild(SearchList);

        _adminSystem.PlayerListChanged += RefreshPlayerList;
        _adminSystem.OverlayEnabled += OverlayEnabled;
        _adminSystem.OverlayDisabled += OverlayDisabled;
        _adminManager.AdminStatusUpdated += OnAdminStatusUpdated;
        _overlayButton.Toggled += OverlayToggled;
        _showDisconnectedButton.Toggled += ShowDisconnectedToggled;

        // Whether the orbit link is offered depends on whether the admin is a ghost, which the rows read when they are built.
        _playerManager.LocalPlayerAttached += OnLocalPlayerChanged;
        _playerManager.LocalPlayerDetached += OnLocalPlayerChanged;

        _configurationManager.OnValueChanged(CCVars.AdminPlayerTabRoleSetting, RoleSettingChanged, true);
        _configurationManager.OnValueChanged(CCVars.AdminPlayerTabColorSetting, ColorSettingChanged, true);
        _configurationManager.OnValueChanged(CCVars.AdminPlayerTabSymbolSetting, SymbolSettingChanged, true);

        RefreshPlayerList(_adminSystem.PlayerList);
    }

    private AdminFlags CurrentFlags()
    {
        return _adminManager.GetAdminData()?.Flags ?? AdminFlags.None;
    }

    private KsAdminPlayersHeader MakeHeader()
    {
        var header = new KsAdminPlayersHeader(_columns);
        header.OnHeaderClicked += HeaderClicked;
        _headerHost.AddChild(header);
        return header;
    }

    /// <summary>
    ///     Asks the server for the database half of the page, and again every <see cref="RefreshInterval"/> while it is shown.
    ///         The system is looked up now and not kept: the entity world is replaced on reconnect.
    /// </summary>
    public void RequestExtras()
    {
        _nextRefresh = _gameTiming.RealTime + RefreshInterval;
        if (_entityManager.TrySystem<KsAdminMenuSystem>(out var system))
            system.RequestPlayers();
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

    /// <summary>
    ///     Starts listening for answers and asks for one. Called whenever the page becomes shown.
    /// </summary>
    public void Subscribe()
    {
        if (!_subscribed && _entityManager.TrySystem<KsAdminMenuSystem>(out var system))
        {
            system.PlayersUpdated += OnPlayersUpdated;
            system.PlayerDetailsReceived += OnPlayerDetailsReceived;
            _subscribed = true;
        }

        RequestExtras();
        RefreshPlayerList(_adminSystem.PlayerList);
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
            return;

        _subscribed = false;
        if (_entityManager.TrySystem<KsAdminMenuSystem>(out var system))
        {
            system.PlayersUpdated -= OnPlayersUpdated;
            system.PlayerDetailsReceived -= OnPlayerDetailsReceived;
        }
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        Unsubscribe();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (VisibleInTree && _gameTiming.RealTime >= _nextRefresh)
            RequestExtras();
    }

    private void OnPlayersUpdated()
    {
        RefreshPlayerList(_adminSystem.PlayerList);
    }

    private void OnLocalPlayerChanged(EntityUid entity)
    {
        RefreshPlayerList(_adminSystem.PlayerList);
    }

    private void OnPlayerDetailsReceived(KsAdminMenuPlayerDetailsEvent details)
    {
        var name = _players.FirstOrDefault(info => info.SessionId == details.UserId)?.Username ?? details.UserId.ToString();
        _detailsWindow ??= new KsAdminPlayerDetailsWindow();
        _detailsWindow.Update(name, details);
        if (!_detailsWindow.IsOpen)
            _detailsWindow.OpenCentered();
    }

    private void OnAdminStatusUpdated()
    {
        var columns = KsAdminPlayerColumnsExtensions.ColumnsFor(CurrentFlags());
        if (columns == _columns)
            return;

        // A permission gained or lost changes which columns exist: the header is rebuilt and the rows follow.
        _columns = columns;
        _headerHost.RemoveAllChildren();
        _header = MakeHeader();
        RefreshPlayerList(_players);
    }

    #region Antag overlay

    private void OverlayEnabled()
    {
        _overlayButton.Checked = true;
    }

    private void OverlayDisabled()
    {
        _overlayButton.Checked = false;
    }

    private void OverlayToggled(bool on)
    {
        if (on)
            _adminSystem.AdminOverlayOn();
        else
            _adminSystem.AdminOverlayOff();
    }

    #endregion

    private void ShowDisconnectedToggled(bool on)
    {
        _showDisconnected = on;
        RefreshPlayerList(_players);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
            return;

        Unsubscribe();
        _detailsWindow?.Close();
        _playerManager.LocalPlayerAttached -= OnLocalPlayerChanged;
        _playerManager.LocalPlayerDetached -= OnLocalPlayerChanged;
        _adminSystem.PlayerListChanged -= RefreshPlayerList;
        _adminSystem.OverlayEnabled -= OverlayEnabled;
        _adminSystem.OverlayDisabled -= OverlayDisabled;
        _adminManager.AdminStatusUpdated -= OnAdminStatusUpdated;

        // The configuration manager outlives this page, which holds the AdminSystem it was made for.
        _configurationManager.UnsubValueChanged(CCVars.AdminPlayerTabRoleSetting, RoleSettingChanged);
        _configurationManager.UnsubValueChanged(CCVars.AdminPlayerTabColorSetting, ColorSettingChanged);
        _configurationManager.UnsubValueChanged(CCVars.AdminPlayerTabSymbolSetting, SymbolSettingChanged);
    }

    #region List

    private void RoleSettingChanged(string value)
    {
        if (!Enum.TryParse(value, out _roleSetting))
            _roleSetting = AdminPlayerTabRoleTypeOption.Subtype;

        RefreshPlayerList(_adminSystem.PlayerList);
    }

    private void ColorSettingChanged(string value)
    {
        if (!Enum.TryParse(value, out _colorSetting))
            _colorSetting = AdminPlayerTabColorOption.Both;

        RefreshPlayerList(_adminSystem.PlayerList);
    }

    private void SymbolSettingChanged(string value)
    {
        if (!Enum.TryParse(value, out _symbolSetting))
            _symbolSetting = AdminPlayerTabSymbolOption.Specific;

        RefreshPlayerList(_adminSystem.PlayerList);
    }

    private KsAdminMenuPlayerExtras? ExtrasOf(PlayerInfo info)
    {
        if (_entityManager.TrySystem<KsAdminMenuSystem>(out var system) && system.TryGetExtras(info.SessionId, out var extras))
            return extras;

        return null;
    }

    private void RefreshPlayerList(IReadOnlyList<PlayerInfo> players)
    {
        _players = players;
        _playerCount.Text = Loc.GetString("player-tab-player-count", ("count", _playerManager.PlayerCount));

        var sorted = players.Where(info => _showDisconnected || info.Connected).ToList();
        sorted.Sort(Compare);

        UpdateHeaderSymbols();

        SearchList.PopulateList(sorted
            .Select(info => (ListData) new KsAdminPlayerListData(info, $"{info.Username} {info.CharacterName} {info.IdentityName} {info.StartingJob}"))
            .ToList());
    }

    private void GenerateRow(ListData data, ListContainerButton button)
    {
        if (data is not KsAdminPlayerListData { Info: var player })
            return;

        var receivedAt = _entityManager.TrySystem<KsAdminMenuSystem>(out var system) ? system.LastPlayersReceivedAt : TimeSpan.Zero;
        var striped = button.Index % 2 == 0;
        var row = new KsAdminPlayerRow(
            player,
            ExtrasOf(player),
            receivedAt,
            _columns,
            KsAdminMenuTable.Background(striped),
            striped,
            _colorSetting,
            _roleSetting,
            _symbolSetting);
        row.BansRequested += (userId, name) => BansRequested?.Invoke(userId, name);
        button.AddChild(row);
        button.ToolTip = $"{player.Username}, {player.CharacterName}, {player.IdentityName}, {player.StartingJob}";
        button.StyleClasses.Clear();
    }

    /// <summary>
    ///     Whether the filter is in the row's text. A filter with no capital letter ignores case, as the stock tab's does.
    /// </summary>
    private bool DataFilterCondition(string filter, ListData listData)
    {
        if (listData is not KsAdminPlayerListData { Info: var info, FilteringString: var text })
            return false;

        if (!_showDisconnected && !info.Connected)
            return false;

        var ignoreCase = filter.All(character => !char.IsLetter(character) || char.IsLower(character));
        return text.Contains(filter, ignoreCase ? StringComparison.CurrentCultureIgnoreCase : StringComparison.CurrentCulture);
    }

    #endregion

    #region Header

    private void UpdateHeaderSymbols()
    {
        _header.ResetText();
        _header.GetHeader(_sortColumn).Text += $" {(_ascending ? ArrowUp : ArrowDown)}";
    }

    private int Compare(PlayerInfo first, PlayerInfo second)
    {
        if (!_ascending)
            (first, second) = (second, first);

        return _sortColumn switch
        {
            KsAdminPlayersColumn.Username => CompareText(first.Username, second.Username),
            KsAdminPlayersColumn.Character => CompareText(first.CharacterName, second.CharacterName),
            KsAdminPlayersColumn.Job => CompareText(first.StartingJob, second.StartingJob),
            KsAdminPlayersColumn.RoleType => second.SortWeight - first.SortWeight,
            KsAdminPlayersColumn.Playtime => TimeSpan.Compare(first.OverallPlaytime ?? default, second.OverallPlaytime ?? default),
            KsAdminPlayersColumn.FirstSeen => Nullable.Compare(ExtrasOf(first)?.FirstSeen, ExtrasOf(second)?.FirstSeen),
            KsAdminPlayersColumn.Connected => Nullable.Compare(ExtrasOf(first)?.ConnectedFor, ExtrasOf(second)?.ConnectedFor),
            KsAdminPlayersColumn.Notes => Nullable.Compare(ExtrasOf(first)?.NotesCount, ExtrasOf(second)?.NotesCount),
            KsAdminPlayersColumn.Bans => Nullable.Compare(ExtrasOf(first)?.ServerBanCount, ExtrasOf(second)?.ServerBanCount),
            KsAdminPlayersColumn.Address => CompareText(ExtrasOf(first)?.Address ?? string.Empty, ExtrasOf(second)?.Address ?? string.Empty),
            _ => 0,
        };
    }

    private static int CompareText(string first, string second)
    {
        return string.Compare(first, second, StringComparison.OrdinalIgnoreCase);
    }

    private void HeaderClicked(KsAdminPlayersColumn column)
    {
        if (_sortColumn == column)
        {
            _ascending = !_ascending;
        }
        else
        {
            _sortColumn = column;
            _ascending = true;
        }

        RefreshPlayerList(_adminSystem.PlayerList);
    }

    #endregion
}
