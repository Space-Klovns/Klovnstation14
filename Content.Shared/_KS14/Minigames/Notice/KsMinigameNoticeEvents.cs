using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Minigames.Notice;

/// <summary>
///     Server to client: a line about a minigame for this player's chat, formatted in the client's culture.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsMinigameChatLineEvent(KsPopupPayload message) : EntityEventArgs
{
    public readonly KsPopupPayload Message = message;
}

/// <summary>Server to ghost client: a line about a minigame for deadchat, formatted in the client's culture.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigameGhostNoticeEvent(KsPopupPayload message) : EntityEventArgs
{
    public readonly KsPopupPayload Message = message;
}

/// <summary>
///     Server to ghost client: a lobby was opened. The client prints the chat line in its own culture, naming the
///         minigame from its prototype.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsMinigameLobbyOpenedEvent(int lobbyId, string hostName, ProtoId<KsMinigamePrototype> minigame) : EntityEventArgs
{
    public readonly int LobbyId = lobbyId;
    public readonly string HostName = hostName;
    public readonly ProtoId<KsMinigamePrototype> Minigame = minigame;
}

/// <summary>Ghost client to server: the player clicked the join link of a notice.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigameNoticeJoinRequestEvent(int lobbyId) : EntityEventArgs
{
    public readonly int LobbyId = lobbyId;
}

/// <summary>Ghost client to server: the player clicked the view link of a notice.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigameNoticeViewRequestEvent(int lobbyId) : EntityEventArgs
{
    public readonly int LobbyId = lobbyId;
}
