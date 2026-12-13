using Content.Shared._KS14.Administration.AdminMenu;

namespace Content.Client._KS14.Administration.AdminMenu;

/// <summary>
///     The F7 menu's side of its requests to the server: sends them, numbers them, and keeps the newest answer of each kind.
///         A page asks for this system each time it needs it and never holds on to it, as the menu's window is disposed with
///         the admin system and the entity world is replaced on reconnect.
/// </summary>
public sealed partial class KsAdminMenuSystem : EntitySystem
{
    private int _playersRequestId;
    private int _playersAnsweredId;

    /// <summary>
    ///     The newest answer to a players request, or null before any came.
    /// </summary>
    public KsAdminMenuPlayersEvent? LastPlayers { get; private set; }

    /// <summary>
    ///     Raised when an answer to the latest players request arrives.
    /// </summary>
    public event Action? PlayersUpdated;

    /// <summary>
    ///     Asks for the players answer. The server may drop a request that follows another too closely, so an answer is
    ///         taken whichever of the requests it answers, and only one older than an answer already taken is dropped.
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
        PlayersUpdated?.Invoke();
    }
}
