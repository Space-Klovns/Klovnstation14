using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Content.Server.Administration;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.Administration.Notes;
using Content.Server.Administration.Systems;
using Content.Server.Database;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Administration;
using Content.Shared.Administration.BanList;
using Content.Shared.Database;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Administration.AdminMenu;

/// <summary>
///     Answers the F7 admin menu's requests. Nothing a client sends is trusted: every handler first checks that the sender is
///         an active admin (a de-adminned admin is not), then that they are not asking faster than the menu ever does.
/// </summary>
public sealed partial class KsAdminMenuSystem : EntitySystem
{
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private IAdminLogManager _adminLogManager = default!;
    [Dependency] private IAdminNotesManager _adminNotesManager = default!;
    [Dependency] private IServerDbManager _dbManager = default!;
    [Dependency] private IPlayerLocator _playerLocator = default!;
    [Dependency] private EuiManager _euiManager = default!;
    [Dependency] private AdminSystem _adminSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private GameTicker _gameTicker = default!;

    /// <summary>
    ///     The least time between two players requests from one admin. The menu asks when a page is shown and on a slow timer;
    ///         a request that comes sooner waits for the gap and is then answered, so the page never ends on an old answer.
    /// </summary>
    public static readonly TimeSpan PlayersMinGap = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     The least time between two connection history lookups from one admin.
    /// </summary>
    public static readonly TimeSpan DetailsMinGap = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     The least time between two bans requests from one admin. Typing in the search box sends one per pause.
    /// </summary>
    public static readonly TimeSpan BansMinGap = TimeSpan.FromSeconds(0.25);

    /// <summary>
    ///     The least time between two pardons, or two opened logs windows, from one admin.
    /// </summary>
    public static readonly TimeSpan ActionMinGap = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     The least time between two round info requests from one admin. Answering costs no database work.
    /// </summary>
    public static readonly TimeSpan RoundMinGap = TimeSpan.FromSeconds(0.25);

    /// <summary>
    ///     How many pardons or logs windows may wait behind the one being run. The menu sends one per click.
    /// </summary>
    public const int MaxQueuedActions = 4;

    /// <summary>
    ///     The most accounts named in one player's <see cref="KsAdminMenuPlayerExtras.SharedWith"/>.
    /// </summary>
    public const int MaxSharedNames = 10;

    /// <summary>
    ///     The longest ban reason sent per player, so a long one does not multiply by the number of players.
    /// </summary>
    public const int MaxReasonLength = 200;

    /// <summary>
    ///     How many bans one page of the Bans page holds. Never the client's choice.
    /// </summary>
    public const int BansPageSize = 50;

    /// <summary>
    ///     The longest search the Bans page runs, so a modified client cannot make the database match a book.
    /// </summary>
    public const int MaxSearchLength = 64;

    /// <summary>
    ///     What an admin without the Pii flag is shown in place of an address or a hardware id, as the ban list window does.
    /// </summary>
    public const string HiddenIdentifier = "*Hidden*";

    /// <summary>
    ///     Each admin's request gates, by user and kind. Sessions are not entities, so this cannot be a component; it is dropped
    ///         when the session disconnects.
    /// </summary>
    private readonly Dictionary<(NetUserId User, KsAdminMenuRequestKind Kind), KsAdminMenuRequestGate> _gates = new();

    /// <summary>
    ///     Test seam: pauses after a database call answered and before permissions are read again.
    /// </summary>
    internal Func<Task>? KsAfterDatabaseForTest;

    private async Task KsDatabaseAnswered()
    {
        if (KsAfterDatabaseForTest is { } waitForTest)
            await waitForTest();
    }

    public override void Initialize()
    {
        base.Initialize();

        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _playerManager.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.Disconnected)
            return;

        foreach (var kind in Enum.GetValues<KsAdminMenuRequestKind>())
        {
            if (!_gates.Remove((args.Session.UserId, kind), out var gate))
                continue;

            // A task still running keeps the gate it started with, so it cannot touch a later session's.
            gate.Closed = true;
            gate.Pending.Clear();
        }
    }

    [SubscribeNetworkEvent]
    private void OnBansRequest(KsAdminMenuBansRequestEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session) || !_adminManager.HasAdminFlag(session, AdminFlags.Ban))
            return;

        var query = BuildBansQuery(request.Query);
        Submit(session, KsAdminMenuRequestKind.Bans, BansMinGap, () => AnswerBansAsync(request.RequestId, query, session));
    }

    /// <summary>
    ///     Pardons a ban as the <c>pardon</c> command does, waits for the database, then sends the page the admin was looking
    ///         at. Two pardons in a row are two things, so they queue (a few at most) and are not coalesced.
    /// </summary>
    [SubscribeNetworkEvent]
    private void OnPardon(KsAdminMenuPardonEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session) || !_adminManager.HasAdminFlag(session, AdminFlags.Ban))
            return;

        Submit(session, KsAdminMenuRequestKind.Pardon, ActionMinGap, () => PardonAsync(request, session), latestOnly: false);
    }

    private async Task PardonAsync(KsAdminMenuPardonEvent request, ICommonSession session)
    {
        var result = KsAdminMenuPardonResult.Pardoned;
        try
        {
            var ban = await _dbManager.GetBanAsync(request.BanId);
            await KsDatabaseAnswered();

            // Same rules as the command: nothing to do for a ban that does not exist or is already pardoned.
            // Flags are read again, since they can change while the database works.
            if (ban == null)
            {
                result = KsAdminMenuPardonResult.NotFound;
            }
            else if (ban.Unban != null)
            {
                result = KsAdminMenuPardonResult.AlreadyPardoned;
            }
            else if (session.Status != SessionStatus.Disconnected
                     && IsMenuAdmin(session)
                     && _adminManager.HasAdminFlag(session, AdminFlags.Ban))
            {
                await _dbManager.AddUnbanAsync(new UnbanDef(request.BanId, session.UserId, DateTimeOffset.Now));
            }
            else
            {
                return;
            }
        }
        catch (Exception exception)
        {
            result = KsAdminMenuPardonResult.Failed;
            Log.Error($"Pardoning ban {request.BanId} from the admin menu failed: {exception}");
        }

        // The page after the pardon, through the same gate as any bans request.
        var query = BuildBansQuery(request.Refresh);
        Submit(session, KsAdminMenuRequestKind.Bans, BansMinGap, () => AnswerBansAsync(request.RefreshRequestId, query, session, result));
    }

    private static KsAdminBanQuery BuildBansQuery(KsAdminBanQueryParams request)
    {
        // Everything in the request is the client's say-so.
        var search = request.Search?.Trim();
        if (search is { Length: > MaxSearchLength })
            search = search[..MaxSearchLength];

        if (string.IsNullOrEmpty(search))
            search = null;

        var status = Enum.IsDefined(request.Status) ? request.Status : KsAdminBanStatusFilter.All;
        return new KsAdminBanQuery(search, request.UserId?.UserId, status, Math.Max(request.Page, 0), BansPageSize);
    }

    /// <summary>
    ///     Whether a search is an address and not a ban number: a bare number such as "123" parses as the address 0.0.0.123,
    ///         and is a ban id first. Only four dotted parts or a colon make it an address.
    /// </summary>
    public static bool TryParseAddressSearch(string? search, [NotNullWhen(true)] out IPAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(search) || int.TryParse(search, out _))
            return false;

        var text = search.Trim();
        if (!text.Contains(':') && text.Count(character => character == '.') != 3)
            return false;

        return IPAddress.TryParse(text, out address);
    }

    /// <summary>
    ///     Whether a bans page is still sent once the database has answered, with the admin's flags as they are by then: Ban
    ///         always, and Pii as well when the page was found by an address, which tells who the address belongs to.
    /// </summary>
    public static bool MayBeSentBans(AdminFlags flags, bool foundByAddress)
    {
        return (flags & AdminFlags.Ban) != 0 && (!foundByAddress || (flags & AdminFlags.Pii) != 0);
    }

    private async Task AnswerBansAsync(int requestId, KsAdminBanQuery query, ICommonSession session, KsAdminMenuPardonResult? pardon = null)
    {
        // Permissions and the session can change while the database works: read them before and again before sending.
        var flags = _adminManager.GetAdminData(session, includeDeAdmin: false)?.Flags ?? AdminFlags.None;

        // A search that is an address finds the bans that cover it, for an admin who may see addresses.
        var byAddress = false;
        if ((flags & AdminFlags.Pii) != 0 && TryParseAddressSearch(query.Search, out var address))
        {
            var covering = await _dbManager.GetBansAsync(address, null, null, null, includeUnbanned: true, BanType.Server);
            await KsDatabaseAnswered();
            query = query with { Search = null, OnlyIds = covering.Select(ban => ban.Id).OfType<int>().ToList() };
            byAddress = true;
        }

        var page = await _dbManager.KsGetAdminMenuBansAsync(query);
        await KsDatabaseAnswered();

        if (session.Status == SessionStatus.Disconnected || !IsMenuAdmin(session))
            return;

        flags = _adminManager.GetAdminData(session, includeDeAdmin: false)?.Flags ?? AdminFlags.None;
        if (!MayBeSentBans(flags, byAddress))
            return;

        var entries = page.Rows.Select(row => BuildBanEntry(row, flags)).ToList();
        RaiseNetworkEvent(new KsAdminMenuBansEvent(requestId, page.Page, BansPageSize, page.Total, entries, pardon), session.Channel);
    }

    /// <summary>
    ///         What one admin is told about one ban. Addresses and hardware ids are <see cref="HiddenIdentifier"/> unless the
    ///         flags include Pii, exactly as the ban list window does it. Pure, so a test can run it over every flag combination.
    /// </summary>
    public static KsAdminMenuBanEntry BuildBanEntry(KsAdminBanRecord record, AdminFlags flags)
    {
        var pii = (flags & AdminFlags.Pii) != 0;
        ImmutableArray<(string address, int cidrMask)> addresses = [(HiddenIdentifier, 0)];
        ImmutableArray<string> hwids = [HiddenIdentifier];
        if (pii)
        {
            addresses = [.. record.Addresses.Select(entry => (entry.Address.ToString(), entry.CidrMask))];
            hwids = [.. record.Hwids.Select(hwid => hwid.ToString())];
        }

        var unban = record.Unban == null
            ? null
            : new SharedUnban(record.Unban.UnbanningAdminName, DateTime.SpecifyKind(record.Unban.UnbanTime, DateTimeKind.Utc));

        var ban = new SharedBan(
            record.Id,
            BanType.Server,
            [.. record.Players.Select(player => new NetUserId(player.UserId))],
            addresses,
            hwids,
            DateTime.SpecifyKind(record.BanTime, DateTimeKind.Utc),
            record.ExpirationTime == null ? null : DateTime.SpecifyKind(record.ExpirationTime.Value, DateTimeKind.Utc),
            record.Reason,
            record.BanningAdminName,
            unban,
            null);

        var now = DateTime.UtcNow;
        var active = record.Unban == null && (record.ExpirationTime == null || record.ExpirationTime > now);
        var players = record.Players.Select(player => new KsAdminMenuBanPlayer(new NetUserId(player.UserId), player.Name)).ToList();
        return new KsAdminMenuBanEntry(ban, players, record.RoundIds.Count > 0 ? record.RoundIds[0] : null, active);
    }

    [SubscribeNetworkEvent]
    private void OnPlayerDetailsRequest(KsAdminMenuPlayerDetailsRequestEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session))
            return;

        Submit(session, KsAdminMenuRequestKind.Details, DetailsMinGap, () => AnswerPlayerDetailsAsync(request.UserId, session));
    }

    private async Task AnswerPlayerDetailsAsync(NetUserId userId, ICommonSession session)
    {
        var connections = await _dbManager.KsGetAdminMenuPlayerConnectionsAsync(userId.UserId);
        await KsDatabaseAnswered();

        // The admin may have been de-adminned or left while the database worked.
        if (session.Status == SessionStatus.Disconnected || !IsMenuAdmin(session))
            return;

        var flags = _adminManager.GetAdminData(session, includeDeAdmin: false)?.Flags ?? AdminFlags.None;
        RaiseNetworkEvent(BuildPlayerDetails(userId, connections, flags), session.Channel);
    }

    /// <summary>
    ///     What one admin is told about who shares a player's connections: counts for every admin, names only with Pii.
    ///         Pure, like <see cref="BuildPlayerExtras"/>.
    /// </summary>
    public static KsAdminMenuPlayerDetailsEvent BuildPlayerDetails(NetUserId userId, KsAdminPlayerConnections connections, AdminFlags flags)
    {
        var pii = (flags & AdminFlags.Pii) != 0;
        List<string> Names(List<KsAdminAccount> accounts) => accounts
            .Select(account => account.Name ?? account.UserId.ToString())
            .Take(MaxSharedNames)
            .ToList();

        return new KsAdminMenuPlayerDetailsEvent(
            userId,
            connections.ByAddress.Count,
            connections.ByHwid.Count,
            pii ? Names(connections.ByAddress) : null,
            pii ? Names(connections.ByHwid) : null);
    }

    [SubscribeNetworkEvent]
    private void OnPlayersRequest(KsAdminMenuPlayersRequestEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session))
            return;

        Submit(session, KsAdminMenuRequestKind.Players, PlayersMinGap, () => AnswerPlayersAsync(request.RequestId, session));
    }

    [SubscribeNetworkEvent]
    private void OnRoundRequest(KsAdminMenuRoundRequestEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session))
            return;

        Submit(session, KsAdminMenuRequestKind.Round, RoundMinGap, () =>
        {
            if (session.Status != SessionStatus.Disconnected && IsMenuAdmin(session))
                RaiseNetworkEvent(new KsAdminMenuRoundEvent(request.RequestId, BuildRoundInfo()), session.Channel);

            return Task.CompletedTask;
        });
    }

    [SubscribeNetworkEvent]
    private void OnOpenPlayerLogs(KsAdminMenuOpenPlayerLogsEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session) || !_adminManager.HasAdminFlag(session, AdminFlags.Logs))
            return;

        Submit(session, KsAdminMenuRequestKind.OpenLogs, ActionMinGap, () => OpenPlayerLogsAsync(request.UserId, session), latestOnly: false);
    }

    private async Task OpenPlayerLogsAsync(NetUserId userId, ICommonSession session)
    {
        string? username = null;
        if (_playerManager.TryGetSessionById(userId, out var target))
            username = target.Name;
        else
        {
            username = (await _playerLocator.LookupIdAsync(userId))?.Username;
            await KsDatabaseAnswered();
        }

        // The lookup may have taken a while: the admin may have lost the flag, or left.
        if (username == null || session.Status == SessionStatus.Disconnected || !_adminManager.HasAdminFlag(session, AdminFlags.Logs))
            return;

        _adminLogManager.Add(LogType.Action, $"{session:actor} opened logs on {username:subject}");
        var logs = new AdminLogsEui();
        _euiManager.OpenEui(logs, session);
        logs.SetLogFilter(search: username);
    }

    private async Task AnswerPlayersAsync(int requestId, ICommonSession session)
    {
        var accounts = new HashSet<NetUserId>(_adminSystem.RoundActivePlayers);
        foreach (var other in _playerManager.Sessions)
            accounts.Add(other.UserId);

        // Only what this admin may be sent is looked up: the rest would be work for nothing.
        var asking = _adminManager.GetAdminData(session, includeDeAdmin: false);
        var includeNotes = _adminNotesManager.CanView(session);
        var includeBans = asking?.HasFlag(AdminFlags.Ban) == true;

        // An online account's bans are matched against the connection the server sees now, not the last the database saw.
        var live = new Dictionary<Guid, KsAdminLiveIdentity>();
        foreach (var account in accounts)
        {
            if (_playerManager.TryGetSessionById(account, out var online) && online.Status != SessionStatus.Disconnected)
            {
                var data = online.Channel.UserData;
                live[account.UserId] = new KsAdminLiveIdentity(online.Channel.RemoteEndPoint.Address, data.HWId, data.ModernHWIds);
            }
        }

        var records = await _dbManager.KsGetAdminMenuPlayerRecordsAsync(
            accounts.Select(account => account.UserId).ToList(), includeNotes, includeBans, live);
        await KsDatabaseAnswered();

        // Permissions and the session can change while the database works: read both again before sending.
        if (session.Status == SessionStatus.Disconnected || !IsMenuAdmin(session))
            return;

        var flags = _adminManager.GetAdminData(session, includeDeAdmin: false)?.Flags ?? AdminFlags.None;
        var canViewNotes = _adminNotesManager.CanView(session);
        var extras = new List<KsAdminMenuPlayerExtras>(accounts.Count);
        foreach (var account in accounts)
        {
            var online = _playerManager.TryGetSessionById(account, out var accountSession) ? accountSession : null;
            records.TryGetValue(account.UserId, out var record);
            extras.Add(BuildPlayerExtras(account, record, GetLiveConnection(online), flags, canViewNotes));
        }

        RaiseNetworkEvent(new KsAdminMenuPlayersEvent(requestId, extras), session.Channel);
    }

    private static KsAdminLiveConnection GetLiveConnection(ICommonSession? session)
    {
        if (session == null || session.Status == SessionStatus.Disconnected)
            return new KsAdminLiveConnection(null, null, null);

        var data = session.Channel.UserData;
        ImmutableTypedHwid? hwid = null;
        if (!data.ModernHWIds.IsDefaultOrEmpty)
            hwid = new ImmutableTypedHwid(data.ModernHWIds[0], HwidType.Modern);
        else if (!data.HWId.IsDefaultOrEmpty)
            hwid = new ImmutableTypedHwid(data.HWId, HwidType.Legacy);

        return new KsAdminLiveConnection(DateTime.UtcNow - session.ConnectedTime, session.Channel.RemoteEndPoint.Address, hwid);
    }

    /// <summary>
    ///     What the server knows about an account's connection right now, null for an offline one.
    /// </summary>
    public readonly record struct KsAdminLiveConnection(TimeSpan? ConnectedFor, IPAddress? Address, ImmutableTypedHwid? Hwid);

    /// <summary>
    ///     Builds what one admin is told about one player. This is the only place the flags decide: a field the admin may not
    ///         see is null here, so nothing the client hides was ever sent. Pure, so a test can run it over every flag combination.
    /// </summary>
    /// <param name="record">What the database knows, null when it has no row (which it would for a player this very tick).</param>
    /// <param name="live">The connection of an online player. Its address and hardware id are preferred to the last the database saw.</param>
    /// <param name="flags">The asking admin's flags, read after the database answered.</param>
    /// <param name="canViewNotes">Whether the asking admin may view notes, which has its own check.</param>
    public static KsAdminMenuPlayerExtras BuildPlayerExtras(
        NetUserId account,
        KsAdminPlayerRecord? record,
        KsAdminLiveConnection live,
        AdminFlags flags,
        bool canViewNotes)
    {
        var pii = (flags & AdminFlags.Pii) != 0;
        var bans = (flags & AdminFlags.Ban) != 0;

        var address = live.Address ?? record?.LastSeenAddress;
        var hwid = live.Hwid ?? record?.LastSeenHwid;
        var sharedAddress = record?.SharedByAddress ?? new List<KsAdminAccount>();
        var sharedHwid = record?.SharedByHwid ?? new List<KsAdminAccount>();

        List<string>? sharedWith = null;
        if (pii)
        {
            sharedWith = sharedAddress.Concat(sharedHwid)
                .Select(shared => shared.Name ?? shared.UserId.ToString())
                .Distinct()
                .Take(MaxSharedNames)
                .ToList();
        }

        var reason = record?.LastBanReason;
        if (reason is { Length: > MaxReasonLength })
            reason = reason[..MaxReasonLength];

        return new KsAdminMenuPlayerExtras(
            account,
            record?.FirstSeen,
            live.ConnectedFor,
            sharedAddress.Count,
            sharedHwid.Count,
            sharedWith,
            canViewNotes ? record?.NotesCount : null,
            canViewNotes ? record?.WatchlistCount : null,
            canViewNotes ? record?.MessageCount : null,
            bans ? record?.ServerBanCount : null,
            bans ? record?.RoleBanCount : null,
            bans ? record?.LastBanId : null,
            bans ? reason : null,
            bans ? record?.LastBanTime : null,
            bans ? record?.HasActiveBan : null,
            pii ? address?.ToString() : null,
            pii ? hwid?.ToString() : null);
    }

    /// <summary>
    ///     Whether the session is an active admin who may open the menu. A de-adminned admin is a player for this.
    /// </summary>
    private bool IsMenuAdmin(ICommonSession session)
    {
        return _adminManager.GetAdminData(session, includeDeAdmin: false)?.CanAdminMenu() == true;
    }

    /// <summary>
    ///     Runs a request for an admin, one of a kind at a time and no closer than <paramref name="minGap"/> apart. A request
    ///         that cannot start yet waits: with <paramref name="latestOnly"/> it replaces the one already waiting (an older
    ///         question has no use once a newer is asked), otherwise it queues behind it, up to <see cref="MaxQueuedActions"/>.
    ///         A failing request is logged and never leaves the admin locked out of the page.
    /// </summary>
    private void Submit(ICommonSession session, KsAdminMenuRequestKind kind, TimeSpan minGap, Func<Task> work, bool latestOnly = true)
    {
        if (!_gates.TryGetValue((session.UserId, kind), out var gate))
            _gates[(session.UserId, kind)] = gate = new KsAdminMenuRequestGate(minGap);

        if (!gate.InFlight && !gate.Scheduled && gate.Pending.Count == 0 && _gameTiming.CurTime >= gate.NextAllowed)
        {
            Start(gate, work);
            return;
        }

        if (latestOnly)
            gate.Pending.Clear();
        else if (gate.Pending.Count >= MaxQueuedActions)
            return;

        gate.Pending.Enqueue(work);
        Drain(gate);
    }

    private void Start(KsAdminMenuRequestGate gate, Func<Task> work)
    {
        gate.InFlight = true;
        gate.NextAllowed = _gameTiming.CurTime + gate.MinGap;
        _ = RunAsync(gate, work);
    }

    private async Task RunAsync(KsAdminMenuRequestGate gate, Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception exception)
        {
            Log.Error($"Answering an admin menu request failed: {exception}");
        }
        finally
        {
            gate.InFlight = false;
            Drain(gate);
        }
    }

    /// <summary>
    ///     Starts the waiting request when the gap allows, or schedules itself for when it does.
    /// </summary>
    private void Drain(KsAdminMenuRequestGate gate, bool gapElapsed = false)
    {
        if (gate.Closed || gate.InFlight || gate.Scheduled || gate.Pending.Count == 0)
            return;

        // A timer that fired is the gap having passed: asking the tick clock again can find a sliver left, and a new timer for
        // a sliver fires in the same update, again and again.
        var wait = gate.NextAllowed - _gameTiming.CurTime;
        if (gapElapsed || wait <= TimeSpan.Zero)
        {
            Start(gate, gate.Pending.Dequeue());
            return;
        }

        gate.Scheduled = true;
        Timer.Spawn(wait, () =>
        {
            gate.Scheduled = false;
            Drain(gate, gapElapsed: true);
        });
    }

    private KsAdminMenuRoundInfo BuildRoundInfo()
    {
        var preset = _gameTicker.CurrentPreset ?? _gameTicker.Preset;
        var runLevel = _gameTicker.RunLevel switch
        {
            GameRunLevel.InRound => KsAdminMenuRunLevel.InRound,
            GameRunLevel.PostRound => KsAdminMenuRunLevel.PostRound,
            _ => KsAdminMenuRunLevel.Lobby,
        };

        LocId? presetTitle = preset?.ModeTitle is { } modeTitle ? modeTitle : null;
        return new KsAdminMenuRoundInfo(_gameTicker.RoundId, preset?.ID, presetTitle, runLevel);
    }
}
