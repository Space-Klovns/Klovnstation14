using System.Collections.Immutable;
using System.Net;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Database;

namespace Content.Server._KS14.Administration.AdminMenu;

/// <summary>
///     What the Bans page asks of the database. Only server bans are listed: a role ban is not a ban from the server.
/// </summary>
/// <param name="Search">
///     A ban id (a whole number), a user id (a GUID), or text matched, ignoring case, against the reason, the banned
///         players' last seen names and the banning admin's.
/// </param>
/// <param name="UserId">Only bans on this account.</param>
/// <param name="Page">Counted from 0. A page past the last is the last.</param>
public sealed record KsAdminBanQuery(string? Search, Guid? UserId, KsAdminBanStatusFilter Status, int Page, int PageSize)
{
    /// <summary>
    ///     Only these bans, when set. How a search by address is run: the system finds the bans covering it and the query pages them.
    /// </summary>
    public IReadOnlyCollection<int>? OnlyIds { get; init; }
}

/// <summary>
///     One page of bans, newest first, and how many there are in all. <see cref="Page"/> is the page given, kept within what
///         exists.
/// </summary>
public sealed record KsAdminBanPage(List<KsAdminBanRecord> Rows, int Total, int Page);

/// <summary>
///     A ban as the menu lists it. Times are UTC. Names are the last the database saw the account use, null for an account it
///         has never seen.
/// </summary>
public sealed record KsAdminBanRecord(
    int Id,
    DateTime BanTime,
    DateTime? ExpirationTime,
    string Reason,
    List<KsAdminBanAccount> Players,
    Guid? BanningAdmin,
    string? BanningAdminName,
    KsAdminUnbanRecord? Unban,
    List<(IPAddress Address, int CidrMask)> Addresses,
    List<ImmutableTypedHwid> Hwids,
    List<int> RoundIds);

public sealed record KsAdminBanAccount(Guid UserId, string? Name);

public sealed record KsAdminUnbanRecord(Guid? UnbanningAdmin, string? UnbanningAdminName, DateTime UnbanTime);

/// <summary>
///     What the Players page shows about one account, beyond what the game already sends. A count or ban field is null
///         when it was not asked for.
/// </summary>
/// <param name="ServerBanCount">Bans placed on the account itself.</param>
/// <param name="HasActiveBan">Whether any server ban on the account is neither pardoned nor expired. An open role ban is not a ban from the server.</param>
/// <param name="SharedByAddress">Other accounts whose last connection came from the address this account last connected from, online or not.</param>
/// <param name="SharedByHwid">Other accounts whose last connection came from this account's hardware id.</param>
public sealed record KsAdminPlayerRecord(
    Guid UserId,
    DateTime? FirstSeen,
    IPAddress? LastSeenAddress,
    ImmutableTypedHwid? LastSeenHwid,
    int? NotesCount,
    int? WatchlistCount,
    int? MessageCount,
    int? ServerBanCount,
    int? RoleBanCount,
    int? LastBanId,
    string? LastBanReason,
    DateTime? LastBanTime,
    bool? HasActiveBan,
    List<KsAdminBanAccount> SharedByAddress,
    List<KsAdminBanAccount> SharedByHwid);

/// <summary>
///     The accounts that share an address or a hardware id with one account at any point in its connection history.
/// </summary>
public sealed record KsAdminPlayerConnections(List<KsAdminBanAccount> ByAddress, List<KsAdminBanAccount> ByHwid);
