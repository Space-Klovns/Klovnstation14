using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Content.Server._KS14.Administration.AdminMenu;
using Content.Server.IP;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Network;

namespace Content.Server.Database;

// The queries behind the F7 admin menu. Plain LINQ through the context both providers share, so neither keeps a copy.
public abstract partial class ServerDbBase
{
    /// <summary>
    ///     One page of server bans, newest first, for the Bans page.
    /// </summary>
    public async Task<KsAdminBanPage> KsGetAdminMenuBansAsync(KsAdminBanQuery query)
    {
        await using var db = await GetDb();
        var context = db.DbContext;
        var now = DateTime.UtcNow;

        var bans = context.Ban.AsNoTracking().Where(ban => ban.Type == BanType.Server);

        switch (query.Status)
        {
            case KsAdminBanStatusFilter.Active:
                bans = bans.Where(ban => ban.Unban == null && (ban.ExpirationTime == null || ban.ExpirationTime > now));
                break;
            case KsAdminBanStatusFilter.Expired:
                bans = bans.Where(ban => ban.Unban == null && ban.ExpirationTime != null && ban.ExpirationTime <= now);
                break;
            case KsAdminBanStatusFilter.Pardoned:
                bans = bans.Where(ban => ban.Unban != null);
                break;
        }

        if (query.OnlyIds is { } onlyIds)
        {
            var ids = onlyIds.ToList();
            bans = bans.Where(ban => ids.Contains(ban.Id));
        }

        if (query.UserId is { } userId)
            bans = bans.Where(ban => ban.Players!.Any(player => player.UserId == userId));

        if (query.Search is { Length: > 0 } search)
        {
            if (int.TryParse(search, out var banId))
            {
                bans = bans.Where(ban => ban.Id == banId);
            }
            else if (Guid.TryParse(search, out var searchedUser))
            {
                bans = bans.Where(ban => ban.Players!.Any(player => player.UserId == searchedUser));
            }
            else
            {
                var text = search.ToLowerInvariant();

                // Both providers fold only ASCII case in SQL (SQLite always, Postgres under a "C" locale), so a reason in another
                // script is matched here, over the reasons of the bans left after the filters above.
                if (text.Any(character => character > 127))
                {
                    var reasons = await bans.Select(ban => new { ban.Id, ban.Reason }).ToListAsync();
                    var reasonIds = reasons
                        .Where(ban => ban.Reason.Contains(text, StringComparison.OrdinalIgnoreCase))
                        .Select(ban => ban.Id)
                        .ToList();
                    bans = bans.Where(ban => reasonIds.Contains(ban.Id));
                }
                else
                {
                    var matchingAccounts = context.Player
                        .Where(player => player.LastSeenUserName.ToLower().Contains(text))
                        .Select(player => player.UserId);

                    bans = bans.Where(ban => ban.Reason.ToLower().Contains(text)
                                             || ban.Players!.Any(player => matchingAccounts.Contains(player.UserId))
                                             || (ban.BanningAdmin != null && matchingAccounts.Contains(ban.BanningAdmin.Value)));
                }
            }
        }

        var total = await bans.CountAsync();
        var pageSize = Math.Max(query.PageSize, 1);
        var page = Math.Clamp(query.Page, 0, Math.Max((total - 1) / pageSize, 0));

        var entities = await bans
            .OrderByDescending(ban => ban.BanTime)
            .ThenByDescending(ban => ban.Id)
            .Skip(page * pageSize)
            .Take(pageSize)
            .Include(ban => ban.Players)
            .Include(ban => ban.Addresses)
            .Include(ban => ban.Hwids)
            .Include(ban => ban.Rounds)
            .Include(ban => ban.Unban)
            .AsSplitQuery()
            .ToListAsync();

        // One query for every name on the page: the banned accounts and both admins.
        var accounts = new HashSet<Guid>();
        foreach (var entity in entities)
        {
            accounts.UnionWith(entity.Players!.Select(player => player.UserId));
            if (entity.BanningAdmin is { } banningAdmin)
                accounts.Add(banningAdmin);

            if (entity.Unban?.UnbanningAdmin is { } unbanningAdmin)
                accounts.Add(unbanningAdmin);
        }

        var accountList = accounts.ToList();
        var names = await context.Player
            .AsNoTracking()
            .Where(player => accountList.Contains(player.UserId))
            .Select(player => new { player.UserId, player.LastSeenUserName })
            .ToDictionaryAsync(player => player.UserId, player => player.LastSeenUserName);

        string? NameOf(Guid? account) => account is { } id && names.TryGetValue(id, out var name) ? name : null;

        var rows = entities.Select(entity => new KsAdminBanRecord(
            entity.Id,
            NormalizeDatabaseTime(entity.BanTime),
            NormalizeDatabaseTime(entity.ExpirationTime),
            entity.Reason,
            entity.Players!.Select(player => new KsAdminAccount(player.UserId, NameOf(player.UserId))).ToList(),
            entity.BanningAdmin,
            NameOf(entity.BanningAdmin),
            entity.Unban == null
                ? null
                : new KsAdminUnbanRecord(entity.Unban.UnbanningAdmin, NameOf(entity.Unban.UnbanningAdmin), NormalizeDatabaseTime(entity.Unban.UnbanTime)),
            entity.Addresses!.Select(address => address.Address.ToTuple()).ToList(),
            entity.Hwids!.Select(hwid => (ImmutableTypedHwid) hwid.HWId).ToList(),
            entity.Rounds!.Select(round => round.RoundId).ToList())).ToList();

        return new KsAdminBanPage(rows, total, page);
    }

    /// <summary>
    ///     What the Players page shows about each of these accounts. The notes and the bans are only looked up when asked for,
    ///         because an admin without the flag for them is not sent them. The server bans are every one that would stop the
    ///         account from connecting (naming it, or covering its address or hardware id), found in one query for all of them.
    /// </summary>
    /// <param name="live">What the server knows of the online accounts' connections, which is preferred to what the database last saw.</param>
    public async Task<Dictionary<Guid, KsAdminPlayerRecord>> KsGetAdminMenuPlayerRecordsAsync(
        IReadOnlyCollection<Guid> userIds,
        bool includeNotes,
        bool includeBans,
        IReadOnlyDictionary<Guid, KsAdminLiveIdentity>? live = null)
    {
        var records = new Dictionary<Guid, KsAdminPlayerRecord>();
        if (userIds.Count == 0)
            return records;

        await using var db = await GetDb();
        var context = db.DbContext;
        var now = DateTime.UtcNow;
        var ids = userIds.Distinct().ToList();

        var players = await context.Player
            .AsNoTracking()
            .Where(player => ids.Contains(player.UserId))
            .ToDictionaryAsync(player => player.UserId);

        // What the admin notes list counts: not deleted, not expired.
        var notes = new Dictionary<Guid, int>();
        var watchlists = new Dictionary<Guid, int>();
        var messages = new Dictionary<Guid, int>();
        if (includeNotes)
        {
            notes = await CountRemarks(context.AdminNotes
                .Where(note => note.PlayerUserId != null && ids.Contains(note.PlayerUserId.Value) && !note.Deleted
                               && (note.ExpirationTime == null || note.ExpirationTime > now))
                .Select(note => note.PlayerUserId!.Value));
            watchlists = await CountRemarks(context.AdminWatchlists
                .Where(watchlist => watchlist.PlayerUserId != null && ids.Contains(watchlist.PlayerUserId.Value) && !watchlist.Deleted
                                    && (watchlist.ExpirationTime == null || watchlist.ExpirationTime > now))
                .Select(watchlist => watchlist.PlayerUserId!.Value));
            messages = await CountRemarks(context.AdminMessages
                .Where(message => message.PlayerUserId != null && ids.Contains(message.PlayerUserId.Value) && !message.Deleted
                                  && (message.ExpirationTime == null || message.ExpirationTime > now))
                .Select(message => message.PlayerUserId!.Value));
        }

        // Every account that last connected from the same address or hardware id, whether or not it is online now.
        var addresses = players.Values.Select(player => player.LastSeenAddress).OfType<IPAddress>().Distinct().ToList();
        var hwids = DistinctHwids(players.Values.Select(player => player.LastSeenHWId?.Hwid).OfType<byte[]>());
        var neighbours = addresses.Count == 0 && hwids.Count == 0
            ? new List<Player>()
            : await context.Player
                .AsNoTracking()
                .Where(other => (other.LastSeenAddress != null && addresses.Contains(other.LastSeenAddress))
                                || (other.LastSeenHWId != null && hwids.Contains(other.LastSeenHWId.Hwid)))
                .ToListAsync();

        var roleBans = new Dictionary<Guid, int>();
        var serverBans = new Dictionary<Guid, List<KsMatchedBan>>();
        if (includeBans)
        {
            roleBans = await CountRemarks(context.BanPlayer
                .Where(banPlayer => ids.Contains(banPlayer.UserId) && banPlayer.Ban!.Type == BanType.Role)
                .Select(banPlayer => banPlayer.UserId));

            serverBans = await KsGetMatchingServerBansAsync(context, ids, players, live);
        }

        foreach (var id in ids)
        {
            players.TryGetValue(id, out var player);

            int? serverBanCount = null, roleBanCount = null, lastBanId = null;
            string? lastBanReason = null;
            DateTime? lastBanTime = null;
            bool? hasActiveBan = null;
            if (includeBans)
            {
                var userBans = serverBans.GetValueOrDefault(id) ?? new List<KsMatchedBan>();
                serverBanCount = userBans.Count;
                roleBanCount = roleBans.GetValueOrDefault(id);
                var last = userBans
                    .OrderByDescending(ban => ban.BanTime)
                    .ThenByDescending(ban => ban.Id)
                    .Cast<KsMatchedBan?>()
                    .FirstOrDefault();
                lastBanId = last?.Id;
                lastBanReason = last?.Reason;
                lastBanTime = last?.BanTime;
                hasActiveBan = userBans.Any(ban => ban.Active);
            }

            records[id] = new KsAdminPlayerRecord(
                id,
                player == null ? null : NormalizeDatabaseTime(player.FirstSeenTime),
                player?.LastSeenAddress,
                player?.LastSeenHWId,
                includeNotes ? notes.GetValueOrDefault(id) : null,
                includeNotes ? watchlists.GetValueOrDefault(id) : null,
                includeNotes ? messages.GetValueOrDefault(id) : null,
                serverBanCount,
                roleBanCount,
                lastBanId,
                lastBanReason,
                lastBanTime,
                hasActiveBan,
                player?.LastSeenAddress == null
                    ? new List<KsAdminAccount>()
                    : neighbours
                        .Where(other => other.UserId != id && player.LastSeenAddress.Equals(other.LastSeenAddress))
                        .Select(other => new KsAdminAccount(other.UserId, other.LastSeenUserName))
                        .ToList(),
                player?.LastSeenHWId == null
                    ? new List<KsAdminAccount>()
                    : neighbours
                        .Where(other => other.UserId != id && other.LastSeenHWId != null
                                        && other.LastSeenHWId.Type == player.LastSeenHWId.Type
                                        && other.LastSeenHWId.Hwid.AsSpan().SequenceEqual(player.LastSeenHWId.Hwid))
                        .Select(other => new KsAdminAccount(other.UserId, other.LastSeenUserName))
                        .ToList());
        }

        return records;
    }

    /// <summary>
    ///     The server bans that match each account the way a ban check at connecting does (<see cref="BanMatcher"/>): they name
    ///         it, or cover its address, or hold its hardware id. One query fetches the bans that could match any of the accounts;
    ///         the address ranges are matched in memory, as the SQLite provider does for every connection.
    /// </summary>
    private async Task<Dictionary<Guid, List<KsMatchedBan>>> KsGetMatchingServerBansAsync(
        ServerDbContext context,
        List<Guid> ids,
        Dictionary<Guid, Player> players,
        IReadOnlyDictionary<Guid, KsAdminLiveIdentity>? live)
    {
        var exemptions = await context.BanExemption
            .AsNoTracking()
            .Where(exemption => ids.Contains(exemption.UserId))
            .ToDictionaryAsync(exemption => exemption.UserId, exemption => exemption.Flags);

        var infos = new Dictionary<Guid, BanMatcher.PlayerInfo>();
        var hwidBytes = new List<byte[]>();
        foreach (var id in ids)
        {
            players.TryGetValue(id, out var player);
            var identity = live?.GetValueOrDefault(id);

            var address = identity?.Address ?? player?.LastSeenAddress;
            var legacy = identity?.LegacyHwid;
            var modern = identity?.ModernHwids;
            if (identity == null && player?.LastSeenHWId is { } lastSeen)
            {
                if (lastSeen.Type == HwidType.Legacy)
                    legacy = [.. lastSeen.Hwid];
                else
                    modern = [[.. lastSeen.Hwid]];
            }

            if (legacy is { IsDefaultOrEmpty: false } legacyBytes)
                hwidBytes.Add(legacyBytes.ToArray());

            foreach (var modernBytes in modern is { IsDefaultOrEmpty: false } modernList ? modernList : [])
            {
                if (!modernBytes.IsDefaultOrEmpty)
                    hwidBytes.Add(modernBytes.ToArray());
            }

            infos[id] = new BanMatcher.PlayerInfo
            {
                Address = address,
                UserId = new NetUserId(id),
                ExemptFlags = exemptions.GetValueOrDefault(id),
                HWId = legacy,
                ModernHWIds = modern,
                IsNewPlayer = player == null,
            };
        }

        var hwids = DistinctHwids(hwidBytes);
        var candidates = await context.Ban
            .AsNoTracking()
            .Where(ban => ban.Type == BanType.Server)
            .Where(ban => ban.Players!.Any(banPlayer => ids.Contains(banPlayer.UserId))
                          || ban.Hwids!.Any(banHwid => hwids.Contains(banHwid.HWId.Hwid))
                          || ban.Addresses!.Any())
            .Include(ban => ban.Players)
            .Include(ban => ban.Addresses)
            .Include(ban => ban.Hwids)
            .Include(ban => ban.Unban)
            .AsSplitQuery()
            .ToListAsync();

        var now = DateTime.UtcNow;
        var matches = candidates.Select(ban =>
        {
            var banTime = NormalizeDatabaseTime(ban.BanTime);
            var expiration = NormalizeDatabaseTime(ban.ExpirationTime);
            var definition = new BanDef(
                ban.Id,
                ban.Type,
                [.. ban.Players!.Select(banPlayer => new NetUserId(banPlayer.UserId))],
                [.. ban.Addresses!.Select(banAddress => banAddress.Address.ToTuple())],
                [.. ban.Hwids!.Select(banHwid => (ImmutableTypedHwid) banHwid.HWId)],
                banTime,
                expiration,
                [],
                TimeSpan.Zero,
                ban.Reason,
                ban.Severity,
                null,
                null,
                ban.ExemptFlags);
            var active = ban.Unban == null && (expiration == null || expiration > now);
            return (Definition: definition, Match: new KsMatchedBan(ban.Id, banTime, ban.Reason, active));
        }).ToList();

        var result = new Dictionary<Guid, List<KsMatchedBan>>();
        foreach (var (id, info) in infos)
        {
            result[id] = matches
                .Where(candidate => BanMatcher.BanMatches(candidate.Definition, info))
                .Select(candidate => candidate.Match)
                .ToList();
        }

        return result;
    }

    /// <summary>
    ///     The same hardware ids once each, so a query is not given one element per connection.
    /// </summary>
    private static List<byte[]> DistinctHwids(IEnumerable<byte[]> hwids)
    {
        var seen = new HashSet<string>();
        return hwids.Where(hwid => seen.Add(Convert.ToHexString(hwid))).ToList();
    }

    /// <summary>
    ///     Every other account that ever connected, successfully or not, from an address or with a hardware id that this one
    ///         connected with. Reads the connection log for the account and so is for one player at a time, on demand. The
    ///         other accounts are grouped by the database, so a shared address costs one row per account and not per connection.
    /// </summary>
    public async Task<KsAdminPlayerConnections> KsGetAdminMenuPlayerConnectionsAsync(Guid userId)
    {
        await using var db = await GetDb();
        var context = db.DbContext;

        // Scalars only: the owned hardware id would otherwise bring the log row's key with it and nothing would be distinct.
        var own = await context.ConnectionLog
            .AsNoTracking()
            .Where(log => log.UserId == userId)
            .Select(log => new { log.Address, Hwid = log.HWId == null ? null : log.HWId.Hwid, Type = log.HWId == null ? HwidType.Modern : log.HWId.Type })
            .Distinct()
            .ToListAsync();

        var addresses = own.Select(log => log.Address).Distinct().ToList();
        var hwids = DistinctHwids(own.Select(log => log.Hwid).OfType<byte[]>());
        var modernHwids = DistinctHwids(own.Where(log => log.Hwid != null && log.Type == HwidType.Modern).Select(log => log.Hwid!));
        var legacyHwids = DistinctHwids(own.Where(log => log.Hwid != null && log.Type == HwidType.Legacy).Select(log => log.Hwid!));
        var empty = new KsAdminPlayerConnections(new List<KsAdminAccount>(), new List<KsAdminAccount>());
        if (addresses.Count == 0 && hwids.Count == 0)
            return empty;

        var byAddress = addresses.Count == 0
            ? new List<Guid>()
            : await context.ConnectionLog
                .AsNoTracking()
                .Where(log => log.UserId != userId && addresses.Contains(log.Address))
                .GroupBy(log => log.UserId)
                .Select(group => new { UserId = group.Key, Last = group.Max(log => log.Time) })
                .OrderByDescending(group => group.Last)
                .Select(group => group.UserId)
                .ToListAsync();

        var byHwid = hwids.Count == 0
            ? new List<Guid>()
            : await context.ConnectionLog
                .AsNoTracking()
                .Where(log => log.UserId != userId && log.HWId != null
                              && ((log.HWId.Type == HwidType.Modern && modernHwids.Contains(log.HWId.Hwid))
                                  || (log.HWId.Type == HwidType.Legacy && legacyHwids.Contains(log.HWId.Hwid))))
                .GroupBy(log => log.UserId)
                .Select(group => new { UserId = group.Key, Last = group.Max(log => log.Time) })
                .OrderByDescending(group => group.Last)
                .Select(group => group.UserId)
                .ToListAsync();

        // Names are only needed for the few that are listed, and are the last the account was seen with.
        var named = byAddress.Take(KsAdminMenuSystem.MaxSharedNames).Concat(byHwid.Take(KsAdminMenuSystem.MaxSharedNames)).Distinct().ToList();
        var names = await context.Player
            .AsNoTracking()
            .Where(player => named.Contains(player.UserId))
            .Select(player => new { player.UserId, player.LastSeenUserName })
            .ToDictionaryAsync(player => player.UserId, player => player.LastSeenUserName);

        // A refused connection may never have made a player row; the log keeps the name it came with.
        var unnamed = named.Where(account => !names.ContainsKey(account)).ToList();
        if (unnamed.Count > 0)
        {
            var logged = await context.ConnectionLog
                .AsNoTracking()
                .Where(log => unnamed.Contains(log.UserId))
                .GroupBy(log => log.UserId)
                .Select(group => new { UserId = group.Key, Name = group.OrderByDescending(log => log.Time).Select(log => log.UserName).First() })
                .ToListAsync();
            foreach (var entry in logged)
            {
                names[entry.UserId] = entry.Name;
            }
        }

        KsAdminAccount Account(Guid account) => new(account, names.GetValueOrDefault(account));
        return new KsAdminPlayerConnections(byAddress.Select(Account).ToList(), byHwid.Select(Account).ToList());
    }

    private static async Task<Dictionary<Guid, int>> CountRemarks(IQueryable<Guid> owners)
    {
        return await owners
            .GroupBy(owner => owner)
            .Select(group => new { Owner = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Owner, group => group.Count);
    }

    private readonly record struct KsMatchedBan(int Id, DateTime BanTime, string Reason, bool Active);
}
