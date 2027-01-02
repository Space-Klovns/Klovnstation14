using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Administration.AdminMenu;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Administration.AdminMenu;

/// <summary>
///     The F7 menu's side of its requests to the server: sends them, numbers them, and keeps the newest answer of each kind.
///         A page asks for this system each time it needs it and never holds on to it, as the menu's window is disposed with
///         the admin system and the entity world is replaced on reconnect.
/// </summary>
public sealed partial class KsAdminMenuSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    private readonly Dictionary<NetUserId, KsAdminMenuPlayerExtras> _extras = new();
    private int _playersRequestId;
    private int _playersAnsweredId;
    private int _bansRequestId;
    private int _bansAnsweredId;

    /// <summary>
    ///     The newest answer to a players request, or null before any came.
    /// </summary>
    public KsAdminMenuPlayersEvent? LastPlayers { get; private set; }

    /// <summary>
    ///     When the newest answer arrived, to add the time since to a connection time it carries.
    /// </summary>
    public TimeSpan LastPlayersReceivedAt { get; private set; }

    /// <summary>
    ///     What the newest answer says about one player, if it said anything.
    /// </summary>
    public bool TryGetExtras(NetUserId userId, [NotNullWhen(true)] out KsAdminMenuPlayerExtras? extras)
    {
        return _extras.TryGetValue(userId, out extras);
    }

    /// <summary>
    ///     Asks the server to open the admin logs on one player. It checks the flag itself.
    /// </summary>
    public void RequestOpenPlayerLogs(NetUserId userId)
    {
        RaiseNetworkEvent(new KsAdminMenuOpenPlayerLogsEvent(userId));
    }

    /// <summary>
    ///     Asks for the connection history lookup on one player: who else ever connected from the same address or hardware id.
    ///         The answer opens a window.
    /// </summary>
    public void RequestPlayerDetails(NetUserId userId)
    {
        RaiseNetworkEvent(new KsAdminMenuPlayerDetailsRequestEvent(userId));
    }

    /// <summary>
    ///     Raised when the answer to a connection history lookup arrives. The Players page shows it.
    /// </summary>
    public event Action<KsAdminMenuPlayerDetailsEvent>? PlayerDetailsReceived;

    [SubscribeNetworkEvent]
    private void OnPlayerDetails(KsAdminMenuPlayerDetailsEvent message)
    {
        PlayerDetailsReceived?.Invoke(message);
    }

    private int _roundRequestId;
    private int _roundAnsweredId;

    /// <summary>
    ///     The newest answer to a round request, or null before any came.
    /// </summary>
    public KsAdminMenuRoundInfo? LastRound { get; private set; }

    /// <summary>
    ///     Raised when an answer to the latest round request arrives.
    /// </summary>
    public event Action? RoundUpdated;

    /// <summary>
    ///     Asks for the round's id and preset, which the server answers without the database.
    /// </summary>
    public void RequestRound()
    {
        RaiseNetworkEvent(new KsAdminMenuRoundRequestEvent(++_roundRequestId));
    }

    [SubscribeNetworkEvent]
    private void OnRound(KsAdminMenuRoundEvent message)
    {
        if (message.RequestId <= _roundAnsweredId)
            return;

        _roundAnsweredId = message.RequestId;
        LastRound = message.Round;
        RoundUpdated?.Invoke();
    }

    /// <summary>
    ///     Raised when an answer to the latest players request arrives.
    /// </summary>
    public event Action? PlayersUpdated;

    /// <summary>
    ///     Asks for the players answer. The server spaces the answers and answers the newest request left waiting, so an answer
    ///         is taken whichever of the requests it answers, and only one older than an answer already taken is dropped.
    /// </summary>
    public void RequestPlayers()
    {
        RaiseNetworkEvent(new KsAdminMenuPlayersRequestEvent(++_playersRequestId));
    }

    [SubscribeNetworkEvent]
    private void OnPlayers(KsAdminMenuPlayersEvent message)
    {
        if (message.RequestId <= _playersAnsweredId)
            return;

        _playersAnsweredId = message.RequestId;
        LastPlayers = message;
        LastPlayersReceivedAt = _gameTiming.RealTime;
        _extras.Clear();
        foreach (var extras in message.Players)
            _extras[extras.UserId] = extras;

        PlayersUpdated?.Invoke();
    }

    /// <summary>
    ///     The newest answer to a bans request, or null before any came.
    /// </summary>
    public KsAdminMenuBansEvent? LastBans { get; private set; }

    /// <summary>
    ///     Raised when an answer to the latest bans request arrives.
    /// </summary>
    public event Action? BansUpdated;

    /// <summary>
    ///     Asks for one page of bans. The server answers only an admin with the Ban flag, spaces the answers and answers the
    ///         newest request left waiting; an answer to a request older than one already taken is dropped here.
    /// </summary>
    public void RequestBans(KsAdminBanQueryParams query)
    {
        RaiseNetworkEvent(new KsAdminMenuBansRequestEvent(++_bansRequestId, query));
    }

    /// <summary>
    ///     Pardons a ban. The server checks the Ban flag, pardons, and answers with what became of it.
    /// </summary>
    public void RequestPardon(int banId)
    {
        RaiseNetworkEvent(new KsAdminMenuPardonEvent(banId));
    }

    /// <summary>
    ///     Raised when a pardon is over, whatever became of it. The database has it by now, so a page asked for now shows it.
    /// </summary>
    public event Action<KsAdminMenuPardonResultEvent>? PardonAnswered;

    [SubscribeNetworkEvent]
    private void OnPardonResult(KsAdminMenuPardonResultEvent message)
    {
        PardonAnswered?.Invoke(message);
    }

    [SubscribeNetworkEvent]
    private void OnBans(KsAdminMenuBansEvent message)
    {
        if (message.RequestId <= _bansAnsweredId)
            return;

        _bansAnsweredId = message.RequestId;
        LastBans = message;
        BansUpdated?.Invoke();
    }
}
