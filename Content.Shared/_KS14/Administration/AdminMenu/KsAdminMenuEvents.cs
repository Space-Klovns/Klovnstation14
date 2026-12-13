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
public sealed class KsAdminMenuPlayersEvent(int requestId, KsAdminMenuRoundInfo round) : EntityEventArgs
{
    public readonly int RequestId = requestId;
    public readonly KsAdminMenuRoundInfo Round = round;
}

/// <summary>
///     What the server knows about the round that the client does not: its id, and the preset it runs.
/// </summary>
/// <param name="RoundId">The round's id, 0 before the first round has been set up.</param>
/// <param name="PresetId">The preset's prototype id, null when none is chosen.</param>
/// <param name="PresetTitle">The locale id of the preset's title, for the client to translate.</param>
/// <param name="RunLevel">Whether the server is in the lobby, in a round, or showing the round's end.</param>
[Serializable, NetSerializable]
public sealed record KsAdminMenuRoundInfo(int RoundId, string? PresetId, string? PresetTitle, KsAdminMenuRunLevel RunLevel);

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
