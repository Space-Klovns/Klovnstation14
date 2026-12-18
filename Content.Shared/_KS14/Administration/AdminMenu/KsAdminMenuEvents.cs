using Content.Shared.Administration.BanList;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Administration.AdminMenu;

/// <summary>
///     Asks the server for what the F7 menu's pages show beyond what every admin already receives. Sent by an admin's client;
///         the server answers only an active admin, one request at a time per player. <see cref="RequestId"/> is echoed so
///         the client can drop an answer to a request it has since replaced.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAdminMenuPlayersRequestEvent(int requestId) : EntityEventArgs
{
    public readonly int RequestId = requestId;
}

/// <summary>
///     The answer to <see cref="KsAdminMenuPlayersRequestEvent"/>. Raw values only: the client formats them, so dates and
///         plurals follow its own culture and not the server's.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAdminMenuPlayersEvent(int requestId, List<KsAdminMenuPlayerExtras> players) : EntityEventArgs
{
    public readonly int RequestId = requestId;

    /// <summary>
    ///     What the Players page shows beyond the player list every admin already receives, one entry per player.
    /// </summary>
    public readonly List<KsAdminMenuPlayerExtras> Players = players;
}

/// <summary>
///     Asks the server for the round's id and preset, which takes no database work.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAdminMenuRoundRequestEvent(int requestId) : EntityEventArgs
{
    public readonly int RequestId = requestId;
}

/// <summary>
///     The answer to <see cref="KsAdminMenuRoundRequestEvent"/>.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAdminMenuRoundEvent(int requestId, KsAdminMenuRoundInfo round) : EntityEventArgs
{
    public readonly int RequestId = requestId;
    public readonly KsAdminMenuRoundInfo Round = round;
}

/// <summary>
///     Asks the server to open the admin logs window on one player, as the player panel's logs button does. Needs the
///         Logs flag; the server checks it.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAdminMenuOpenPlayerLogsEvent(NetUserId userId) : EntityEventArgs
{
    public readonly NetUserId UserId = userId;
}

/// <summary>
///     Asks the server for the full connection history of one player, to list every other account that ever connected from
///         the same address or hardware id. Costs the server a query over the connection log, so it is sent on demand, for one
///         player at a time, and never for the whole list.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAdminMenuPlayerDetailsRequestEvent(NetUserId userId) : EntityEventArgs
{
    public readonly NetUserId UserId = userId;
}

/// <summary>
///     The answer to <see cref="KsAdminMenuPlayerDetailsRequestEvent"/>.
/// </summary>
/// <param name="userId">The player asked about.</param>
/// <param name="addressCount">Other accounts that ever connected from an address this account connected from.</param>
/// <param name="hwidCount">Other accounts that ever connected with a hardware id this account connected with.</param>
/// <param name="addressNames">Names of the first, null without the Pii flag, as is <paramref name="hwidNames"/>.</param>
[Serializable, NetSerializable]
public sealed class KsAdminMenuPlayerDetailsEvent(
    NetUserId userId,
    int addressCount,
    int hwidCount,
    List<string>? addressNames,
    List<string>? hwidNames) : EntityEventArgs
{
    public readonly NetUserId UserId = userId;
    public readonly int AddressCount = addressCount;
    public readonly int HwidCount = hwidCount;
    public readonly List<string>? AddressNames = addressNames;
    public readonly List<string>? HwidNames = hwidNames;
}

/// <summary>
///     What the Players page knows about one player beyond the stock player list. A field the receiving admin's flags do not
///         cover is null (or empty), never a placeholder, and the server leaves it out rather than the client hiding it.
/// </summary>
/// <param name="FirstSeen">When the account was first recorded (UTC), null for an account the database has never seen.</param>
/// <param name="ConnectedFor">How long the player has been connected as of sending, null when offline. A span and not a time, so the client's clock does not matter.</param>
/// <param name="SharedAddressCount">Other accounts whose last connection came from the same address, online or not.</param>
/// <param name="SharedHwidCount">Other accounts whose last connection came from the same hardware id.</param>
/// <param name="SharedWith">Names of the accounts behind both counts. Only sent to an admin with the Pii flag.</param>
/// <param name="NotesCount">Admin notes. Null without the flag to view notes, as are the next two.</param>
/// <param name="WatchlistCount">Watchlist entries.</param>
/// <param name="MessageCount">Admin messages.</param>
/// <param name="ServerBanCount">Server bans that name the account or match its address or hardware id. Null without the Ban flag, as are the fields down to <paramref name="HasActiveBan"/>.</param>
/// <param name="RoleBanCount">Role bans placed on the account.</param>
/// <param name="LastBanId">The newest server ban.</param>
/// <param name="LastBanReason">Its reason, which is player data and not UI text.</param>
/// <param name="LastBanTime">When it was placed (UTC).</param>
/// <param name="HasActiveBan">Whether any of those server bans is neither pardoned nor expired.</param>
/// <param name="Address">The player's address, or the last the database saw. Only sent to an admin with the Pii flag, as is <paramref name="Hwid"/>.</param>
[Serializable, NetSerializable]
public sealed record KsAdminMenuPlayerExtras(
    NetUserId UserId,
    DateTime? FirstSeen,
    TimeSpan? ConnectedFor,
    int SharedAddressCount,
    int SharedHwidCount,
    List<string>? SharedWith,
    int? NotesCount,
    int? WatchlistCount,
    int? MessageCount,
    int? ServerBanCount,
    int? RoleBanCount,
    int? LastBanId,
    string? LastBanReason,
    DateTime? LastBanTime,
    bool? HasActiveBan,
    string? Address,
    string? Hwid);

/// <summary>
///     What the server knows about the round that the client does not: its id, and the preset it runs.
/// </summary>
/// <param name="RoundId">The round's id, 0 before the first round has been set up.</param>
/// <param name="PresetId">The preset's prototype id, null when none is chosen.</param>
/// <param name="PresetTitle">The locale id of the preset's title, for the client to translate.</param>
/// <param name="RunLevel">Whether the server is in the lobby, in a round, or showing the round's end.</param>
[Serializable, NetSerializable]
public sealed record KsAdminMenuRoundInfo(int RoundId, string? PresetId, LocId? PresetTitle, KsAdminMenuRunLevel RunLevel);

/// <summary>
///     The server's <c>GameRunLevel</c>, which only the server's code can name.
/// </summary>
[Serializable, NetSerializable]
public enum KsAdminMenuRunLevel : byte
{
    Lobby,
    InRound,
    PostRound,
}

/// <summary>
///     Which bans the menu's Bans page lists, by what has become of them.
/// </summary>
[Serializable, NetSerializable]
public enum KsAdminBanStatusFilter : byte
{
    All,

    /// <summary>
    ///     Not pardoned and not yet expired.
    /// </summary>
    Active,

    /// <summary>
    ///     Ran out by itself. A pardoned ban is <see cref="Pardoned"/> whether or not it would have expired.
    /// </summary>
    Expired,

    Pardoned,
}

/// <summary>
///     Asks the server for one page of the Bans page's list. Needs the Ban flag. Nothing here is trusted: the server clamps the
///         page, cuts the search short and ignores a status it does not know.
/// </summary>
/// <param name="RequestId">Echoed in the answer, so the client can drop one to a request it has since replaced.</param>
/// <param name="Search">A ban id, a user id, or text matched against the reason and the names involved.</param>
/// <param name="UserId">Only bans on this account.</param>
/// <param name="Page">Counted from 0. The page size is the server's.</param>
[Serializable, NetSerializable]
public sealed class KsAdminMenuBansRequestEvent(int requestId, KsAdminBanQueryParams query) : EntityEventArgs
{
    public readonly int RequestId = requestId;
    public readonly KsAdminBanQueryParams Query = query;
}

/// <summary>
///     What a bans page is read by, shared by a plain request and the refresh after a pardon.
/// </summary>
[Serializable, NetSerializable]
public sealed record KsAdminBanQueryParams(string? Search, NetUserId? UserId, KsAdminBanStatusFilter Status, int Page);

/// <summary>
///     Pardons one ban and asks for the page the Bans page shows, which is the answer to this. Needs the Ban flag. The server
///         runs the same pardon as the <c>pardon</c> command, waits for it, and then reads the page, so the answer is the list
///         after the pardon and not a guess at when the database has it.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsAdminMenuPardonEvent(int banId, int refreshRequestId, KsAdminBanQueryParams refresh) : EntityEventArgs
{
    public readonly int BanId = banId;

    /// <summary>
    ///     The id the page after the pardon is answered with, as a plain request's.
    /// </summary>
    public readonly int RefreshRequestId = refreshRequestId;
    public readonly KsAdminBanQueryParams Refresh = refresh;
}

/// <summary>
///     The answer to <see cref="KsAdminMenuBansRequestEvent"/>: a page of bans, newest first.
/// </summary>
/// <param name="Page">The page sent, which is the one asked for kept within what exists.</param>
/// <param name="PageSize">How many bans a full page holds.</param>
/// <param name="TotalCount">How many bans match, over all pages.</param>
[Serializable, NetSerializable]
public sealed class KsAdminMenuBansEvent(int requestId, int page, int pageSize, int totalCount, List<KsAdminMenuBanEntry> bans, KsAdminMenuPardonResult? pardon = null) : EntityEventArgs
{
    /// <summary>
    ///     What became of the pardon this page answers, null when it answers a plain request.
    /// </summary>
    public readonly KsAdminMenuPardonResult? Pardon = pardon;

    public readonly int RequestId = requestId;
    public readonly int Page = page;
    public readonly int PageSize = pageSize;
    public readonly int TotalCount = totalCount;
    public readonly List<KsAdminMenuBanEntry> Bans = bans;
}

/// <summary>
///     How a pardon ended, so the admin is told when nothing was pardoned.
/// </summary>
[Serializable, NetSerializable]
public enum KsAdminMenuPardonResult : byte
{
    Pardoned,
    NotFound,
    AlreadyPardoned,
    Failed,
}

/// <summary>
///     One ban of the Bans page. The ban is upstream's <see cref="SharedBan"/>, whose addresses and hardware ids read
///         <c>*Hidden*</c> for an admin without the Pii flag, decided by the server.
/// </summary>
/// <param name="Players">The accounts the ban names, with the last name the database saw for each, null for an account it never saw.</param>
/// <param name="RoundId">The round the ban was placed in, if it was in one.</param>
/// <param name="Active">Whether the ban is neither pardoned nor expired, by the server's clock: a client's may be wrong.</param>
[Serializable, NetSerializable]
public sealed record KsAdminMenuBanEntry(SharedBan Ban, List<KsAdminMenuBanPlayer> Players, int? RoundId, bool Active);

/// <summary>
///     An account named by a ban, and the name the database last saw it use.
/// </summary>
[Serializable, NetSerializable]
public sealed record KsAdminMenuBanPlayer(NetUserId UserId, string? Name);
