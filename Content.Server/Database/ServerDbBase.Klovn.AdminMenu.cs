using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Content.Server._KS14.Administration.AdminMenu;
using Content.Server.IP;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Database;
using Microsoft.EntityFrameworkCore;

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

        if (query.Search?.Trim() is { Length: > 0 } search)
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
                var matchingAccounts = context.Player
                    .Where(player => player.LastSeenUserName.ToLower().Contains(text))
                    .Select(player => player.UserId);

                bans = bans.Where(ban => ban.Reason.ToLower().Contains(text)
                                         || ban.Players!.Any(player => matchingAccounts.Contains(player.UserId))
                                         || (ban.BanningAdmin != null && matchingAccounts.Contains(ban.BanningAdmin.Value)));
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
            entity.Players!.Select(player => new KsAdminBanAccount(player.UserId, NameOf(player.UserId))).ToList(),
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
    ///         because an admin without the flag for them is not sent them.
    /// </summary>
    public async Task<Dictionary<Guid, KsAdminPlayerRecord>> KsGetAdminMenuPlayerRecordsAsync(
        IReadOnlyCollection<Guid> userIds,
        bool includeNotes,
        bool includeBans)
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
        var hwids = players.Values.Select(player => player.LastSeenHWId?.Hwid).OfType<byte[]>().ToList();
        var neighbours = addresses.Count == 0 && hwids.Count == 0
            ? new List<Player>()
            : await context.Player
                .AsNoTracking()
                .Where(other => (other.LastSeenAddress != null && addresses.Contains(other.LastSeenAddress))
                                || (other.LastSeenHWId != null && hwids.Contains(other.LastSeenHWId.Hwid)))
                .ToListAsync();

        var bansByUser = new Dictionary<Guid, List<PlayerBan>>();
        if (includeBans)
        {
            var playerBans = await context.BanPlayer
                .AsNoTracking()
                .Where(banPlayer => ids.Contains(banPlayer.UserId))
                .Select(banPlayer => new
                {
                    banPlayer.UserId,
                    Ban = new PlayerBan(
                        banPlayer.Ban!.Id,
                        banPlayer.Ban.Type,
                        banPlayer.Ban.BanTime,
                        banPlayer.Ban.Reason,
                        banPlayer.Ban.Unban == null && (banPlayer.Ban.ExpirationTime == null || banPlayer.Ban.ExpirationTime > now)),
                })
                .ToListAsync();

            foreach (var playerBan in playerBans)
            {
                if (!bansByUser.TryGetValue(playerBan.UserId, out var list))
                    bansByUser[playerBan.UserId] = list = new List<PlayerBan>();

                list.Add(playerBan.Ban);
            }
        }

        foreach (var id in ids)
        {
            players.TryGetValue(id, out var player);

            int? serverBans = null, roleBans = null, lastBanId = null;
            string? lastBanReason = null;
            DateTime? lastBanTime = null;
            bool? hasActiveBan = null;
            if (includeBans)
            {
                var userBans = bansByUser.GetValueOrDefault(id) ?? new List<PlayerBan>();
                serverBans = userBans.Count(ban => ban.Type == BanType.Server);
                roleBans = userBans.Count(ban => ban.Type == BanType.Role);
                var last = userBans
                    .Where(ban => ban.Type == BanType.Server)
                    .OrderByDescending(ban => ban.BanTime)
                    .ThenByDescending(ban => ban.Id)
                    .Cast<PlayerBan?>()
                    .FirstOrDefault();
                lastBanId = last?.Id;
                lastBanReason = last?.Reason;
                lastBanTime = last == null ? null : NormalizeDatabaseTime(last.Value.BanTime);
                hasActiveBan = userBans.Any(ban => ban.Type == BanType.Server && ban.Active);
            }

            records[id] = new KsAdminPlayerRecord(
                id,
                player == null ? null : NormalizeDatabaseTime(player.FirstSeenTime),
                player?.LastSeenAddress,
                player?.LastSeenHWId,
                includeNotes ? notes.GetValueOrDefault(id) : null,
                includeNotes ? watchlists.GetValueOrDefault(id) : null,
                includeNotes ? messages.GetValueOrDefault(id) : null,
                serverBans,
                roleBans,
                lastBanId,
                lastBanReason,
                lastBanTime,
                hasActiveBan,
                player?.LastSeenAddress == null
                    ? new List<KsAdminBanAccount>()
                    : neighbours
                        .Where(other => other.UserId != id && player.LastSeenAddress.Equals(other.LastSeenAddress))
                        .Select(other => new KsAdminBanAccount(other.UserId, other.LastSeenUserName))
                        .ToList(),
                player?.LastSeenHWId == null
                    ? new List<KsAdminBanAccount>()
                    : neighbours
                        .Where(other => other.UserId != id && other.LastSeenHWId != null
                                        && other.LastSeenHWId.Type == player.LastSeenHWId.Type
                                        && other.LastSeenHWId.Hwid.AsSpan().SequenceEqual(player.LastSeenHWId.Hwid))
                        .Select(other => new KsAdminBanAccount(other.UserId, other.LastSeenUserName))
                        .ToList());
        }

        return records;
    }

    /// <summary>
    ///     Every other account that ever connected, successfully or not, from an address or with a hardware id that this one
    ///         connected with. Reads the whole connection log for the account and so is for one player at a time, on demand.
    /// </summary>
    public async Task<KsAdminPlayerConnections> KsGetAdminMenuPlayerConnectionsAsync(Guid userId)
    {
        await using var db = await GetDb();
        var context = db.DbContext;

        var own = await context.ConnectionLog
            .AsNoTracking()
            .Where(log => log.UserId == userId)
            .Select(log => new { log.Address, log.HWId })
            .Distinct()
            .ToListAsync();

        var addresses = own.Select(log => log.Address).Distinct().ToList();
        var hwids = own.Where(log => log.HWId != null).Select(log => log.HWId!.Hwid).ToList();
        if (addresses.Count == 0 && hwids.Count == 0)
            return new KsAdminPlayerConnections(new List<KsAdminBanAccount>(), new List<KsAdminBanAccount>());

        var neighbours = await context.ConnectionLog
            .AsNoTracking()
            .Where(log => log.UserId != userId
                          && (addresses.Contains(log.Address) || (log.HWId != null && hwids.Contains(log.HWId.Hwid))))
            .OrderByDescending(log => log.Time)
            .ToListAsync();

        // Newest first, so the first name seen for an account is the last it connected as.
        List<KsAdminBanAccount> Accounts(IEnumerable<ConnectionLog> logs) => logs
            .GroupBy(log => log.UserId)
            .Select(group => new KsAdminBanAccount(group.Key, group.First().UserName))
            .ToList();

        var ownHwids = own.Where(log => log.HWId != null).Select(log => log.HWId!).ToList();
        return new KsAdminPlayerConnections(
            Accounts(neighbours.Where(log => addresses.Contains(log.Address))),
            Accounts(neighbours.Where(log => log.HWId != null
                                             && ownHwids.Any(own => own.Type == log.HWId.Type && own.Hwid.AsSpan().SequenceEqual(log.HWId.Hwid)))));
    }

    private static async Task<Dictionary<Guid, int>> CountRemarks(IQueryable<Guid> owners)
    {
        return await owners
            .GroupBy(owner => owner)
            .Select(group => new { Owner = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Owner, group => group.Count);
    }

    private readonly record struct PlayerBan(int Id, BanType Type, DateTime BanTime, string Reason, bool Active);
}
