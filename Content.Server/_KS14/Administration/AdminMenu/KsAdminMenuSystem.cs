using System.Collections.Immutable;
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
using Content.Shared.Database;
using Robust.Server.Player;
using Robust.Shared.Enums;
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
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private IAdminNotesManager _adminNotes = default!;
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private IPlayerLocator _playerLocator = default!;
    [Dependency] private EuiManager _euiManager = default!;
    [Dependency] private AdminSystem _adminSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private GameTicker _gameTicker = default!;

    /// <summary>
    ///     The least time between two requests of the same kind from one admin. The menu asks when a page is shown and on a
    ///         slow timer, so this is only ever met by a modified client.
    /// </summary>
    public static readonly TimeSpan PlayersMinGap = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     When each admin may next be answered, keyed by user. Sessions are not entities, so this cannot be a component;
    ///         it is dropped when the session disconnects.
    /// </summary>
    private readonly Dictionary<NetUserId, TimeSpan> _nextPlayersAnswer = new();

    /// <summary>
    ///     The admins whose players request is being answered, so a second one waits for the first rather than starting
    ///         another round of database queries. Dropped with the session, like <see cref="_nextPlayersAnswer"/>.
    /// </summary>
    private readonly HashSet<NetUserId> _playersInFlight = new();

    /// <summary>
    ///     As <see cref="_nextPlayersAnswer"/>, for the connection history lookup, which costs more.
    /// </summary>
    private readonly Dictionary<NetUserId, TimeSpan> _nextDetailsAnswer = new();

    /// <summary>
    ///     The least time between two connection history lookups from one admin.
    /// </summary>
    public static readonly TimeSpan DetailsMinGap = TimeSpan.FromSeconds(2);

    private readonly HashSet<NetUserId> _detailsInFlight = new();

    /// <summary>
    ///     The most accounts named in one player's <see cref="KsAdminMenuPlayerExtras.SharedWith"/>.
    /// </summary>
    public const int MaxSharedNames = 10;

    /// <summary>
    ///     The longest ban reason sent per player, so a long one does not multiply by the number of players.
    /// </summary>
    public const int MaxReasonLength = 200;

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

        _nextPlayersAnswer.Remove(args.Session.UserId);
        _playersInFlight.Remove(args.Session.UserId);
        _nextDetailsAnswer.Remove(args.Session.UserId);
        _detailsInFlight.Remove(args.Session.UserId);
    }

    [SubscribeNetworkEvent]
    private void OnPlayerDetailsRequest(KsAdminMenuPlayerDetailsRequestEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session) || _detailsInFlight.Contains(session.UserId) || !TryBeginRequest(session, _nextDetailsAnswer, DetailsMinGap))
            return;

        _detailsInFlight.Add(session.UserId);
        _ = AnswerPlayerDetailsAsync(request.UserId, session);
    }

    private async Task AnswerPlayerDetailsAsync(NetUserId userId, ICommonSession session)
    {
        try
        {
            var connections = await _db.KsGetAdminMenuPlayerConnectionsAsync(userId.UserId);

            // The admin may have been de-adminned or left while the database worked.
            if (session.Status == SessionStatus.Disconnected || !IsMenuAdmin(session))
                return;

            var flags = _adminManager.GetAdminData(session, includeDeAdmin: false)?.Flags ?? AdminFlags.None;
            RaiseNetworkEvent(BuildPlayerDetails(userId, connections, flags), session.Channel);
        }
        catch (Exception exception)
        {
            Log.Error($"Answering the admin menu's player details request failed: {exception}");
        }
        finally
        {
            _detailsInFlight.Remove(session.UserId);
        }
    }

    /// <summary>
    ///     What one admin is told about who shares a player's connections: counts for every admin, names only with Pii.
    ///         Pure, like <see cref="BuildPlayerExtras"/>.
    /// </summary>
    public static KsAdminMenuPlayerDetailsEvent BuildPlayerDetails(NetUserId userId, KsAdminPlayerConnections connections, AdminFlags flags)
    {
        var pii = (flags & AdminFlags.Pii) != 0;
        List<string> Names(List<KsAdminBanAccount> accounts) => accounts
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
        if (!IsMenuAdmin(session) || _playersInFlight.Contains(session.UserId) || !TryBeginRequest(session, _nextPlayersAnswer, PlayersMinGap))
            return;

        _playersInFlight.Add(session.UserId);
        _ = AnswerPlayersAsync(request.RequestId, session);
    }

    [SubscribeNetworkEvent]
    private void OnOpenPlayerLogs(KsAdminMenuOpenPlayerLogsEvent request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        if (!IsMenuAdmin(session) || !_adminManager.HasAdminFlag(session, AdminFlags.Logs))
            return;

        _ = OpenPlayerLogsAsync(request.UserId, session);
    }

    private async Task OpenPlayerLogsAsync(NetUserId userId, ICommonSession session)
    {
        try
        {
            string? username = null;
            if (_playerManager.TryGetSessionById(userId, out var target))
                username = target.Name;
            else
                username = (await _playerLocator.LookupIdAsync(userId))?.Username;

            // The lookup may have taken a while: the admin may have lost the flag, or left.
            if (username == null || session.Status == SessionStatus.Disconnected || !_adminManager.HasAdminFlag(session, AdminFlags.Logs))
                return;

            _adminLog.Add(LogType.Action, $"{session:actor} opened logs on {username:subject}");
            var logs = new AdminLogsEui();
            _euiManager.OpenEui(logs, session);
            logs.SetLogFilter(search: username);
        }
        catch (Exception exception)
        {
            Log.Error($"Opening the logs on {userId} failed: {exception}");
        }
    }

    private async Task AnswerPlayersAsync(int requestId, ICommonSession session)
    {
        try
        {
            var accounts = new HashSet<NetUserId>(_adminSystem.RoundActivePlayers);
            foreach (var other in _playerManager.Sessions)
                accounts.Add(other.UserId);

            // Only what this admin may be sent is looked up: the rest would be work for nothing.
            var asking = _adminManager.GetAdminData(session, includeDeAdmin: false);
            var includeNotes = _adminNotes.CanView(session);
            var includeBans = asking?.HasFlag(AdminFlags.Ban) == true;
            var records = await _db.KsGetAdminMenuPlayerRecordsAsync(accounts.Select(account => account.UserId).ToList(), includeNotes, includeBans);

            if (includeBans)
            {
                foreach (var account in accounts)
                {
                    if (records.TryGetValue(account.UserId, out var record))
                        records[account.UserId] = await WithMatchingBansAsync(account, record);
                }
            }

            // Permissions and the session can change while the database works: read both again before sending.
            if (session.Status == SessionStatus.Disconnected || !IsMenuAdmin(session))
                return;

            var flags = _adminManager.GetAdminData(session, includeDeAdmin: false)?.Flags ?? AdminFlags.None;
            var canViewNotes = _adminNotes.CanView(session);
            var extras = new List<KsAdminMenuPlayerExtras>(accounts.Count);
            foreach (var account in accounts)
            {
                var online = _playerManager.TryGetSessionById(account, out var accountSession) ? accountSession : null;
                records.TryGetValue(account.UserId, out var record);
                extras.Add(BuildPlayerExtras(account, record, GetLiveConnection(online), flags, canViewNotes));
            }

            RaiseNetworkEvent(new KsAdminMenuPlayersEvent(requestId, BuildRoundInfo(), extras), session.Channel);
        }
        catch (Exception exception)
        {
            // A failed query must not leave the admin locked out of the page.
            Log.Error($"Answering the admin menu's players request failed: {exception}");
        }
        finally
        {
            _playersInFlight.Remove(session.UserId);
        }
    }

    /// <summary>
    ///     Replaces the account's own bans with every server ban that names it or its address or hardware id, as a ban check
    ///         at connecting does.
    /// </summary>
    private async Task<KsAdminPlayerRecord> WithMatchingBansAsync(NetUserId account, KsAdminPlayerRecord record)
    {
        IPAddress? address = record.LastSeenAddress;
        ImmutableArray<byte>? legacyHwid = null;
        ImmutableArray<ImmutableArray<byte>>? modernHwids = null;
        if (_playerManager.TryGetSessionById(account, out var online))
        {
            address = online.Channel.RemoteEndPoint.Address;
            var data = online.Channel.UserData;
            legacyHwid = data.HWId;
            modernHwids = data.ModernHWIds;
        }
        else if (record.LastSeenHwid is { } hwid)
        {
            if (hwid.Type == HwidType.Legacy)
                legacyHwid = hwid.Hwid;
            else
                modernHwids = [hwid.Hwid];
        }

        var bans = await _db.GetBansAsync(address, account, legacyHwid, modernHwids, includeUnbanned: true, type: BanType.Server);
        var now = DateTimeOffset.UtcNow;
        var last = bans.OrderByDescending(ban => ban.BanTime).ThenByDescending(ban => ban.Id ?? 0).FirstOrDefault();
        return record with
        {
            ServerBanCount = bans.Count,
            LastBanId = last?.Id,
            LastBanReason = last?.Reason,
            LastBanTime = last?.BanTime.UtcDateTime,
            HasActiveBan = bans.Any(ban => ban.Unban == null && (ban.ExpirationTime == null || ban.ExpirationTime > now)),
        };
    }

    private static KsAdminPlayerConnection GetLiveConnection(ICommonSession? session)
    {
        if (session == null || session.Status == SessionStatus.Disconnected)
            return new KsAdminPlayerConnection(null, null, null);

        var data = session.Channel.UserData;
        ImmutableTypedHwid? hwid = null;
        if (!data.ModernHWIds.IsDefaultOrEmpty)
            hwid = new ImmutableTypedHwid(data.ModernHWIds[0], HwidType.Modern);
        else if (!data.HWId.IsDefaultOrEmpty)
            hwid = new ImmutableTypedHwid(data.HWId, HwidType.Legacy);

        return new KsAdminPlayerConnection(DateTime.UtcNow - session.ConnectedTime, session.Channel.RemoteEndPoint.Address, hwid);
    }

    /// <summary>
    ///     What the server knows about an account's connection right now, null for an offline one.
    /// </summary>
    public readonly record struct KsAdminPlayerConnection(TimeSpan? ConnectedFor, IPAddress? Address, ImmutableTypedHwid? Hwid);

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
        KsAdminPlayerConnection live,
        AdminFlags flags,
        bool canViewNotes)
    {
        var pii = (flags & AdminFlags.Pii) != 0;
        var bans = (flags & AdminFlags.Ban) != 0;

        var address = live.Address ?? record?.LastSeenAddress;
        var hwid = live.Hwid ?? record?.LastSeenHwid;
        var sharedAddress = record?.SharedByAddress ?? new List<KsAdminBanAccount>();
        var sharedHwid = record?.SharedByHwid ?? new List<KsAdminBanAccount>();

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

    private bool TryBeginRequest(ICommonSession session, Dictionary<NetUserId, TimeSpan> nextAnswer, TimeSpan minGap)
    {
        var now = _gameTiming.CurTime;
        if (nextAnswer.TryGetValue(session.UserId, out var allowedAt) && now < allowedAt)
            return false;

        nextAnswer[session.UserId] = now + minGap;
        return true;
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

        return new KsAdminMenuRoundInfo(_gameTicker.RoundId, preset?.ID, preset?.ModeTitle, runLevel);
    }
}
