using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Eui;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Minigames;

/// <summary>What one viewer's minigames window shows.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigamesEuiState(
    List<ProtoId<KsMinigamePrototype>> types,
    List<KsMinigameLobbyEntry> lobbies,
    KsMinigameLobbyDetail? own,
    KsPopupPayload? cannotCreate,
    bool isAdmin) : EuiStateBase
{
    public List<ProtoId<KsMinigamePrototype>> Types = types;
    public List<KsMinigameLobbyEntry> Lobbies = lobbies;

    /// <summary>The lobby the viewer is in, or null for the browser.</summary>
    public KsMinigameLobbyDetail? Own = own;

    /// <summary>Why the viewer cannot create a lobby, or null if they can.</summary>
    public KsPopupPayload? CannotCreate = cannotCreate;

    public bool IsAdmin = isAdmin;
}

/// <summary>One row of the lobby list.</summary>
/// <param name="Summary">Locale ids of the chosen values of options shown in the browser.</param>
[Serializable, NetSerializable]
public sealed record KsMinigameLobbyEntry(
    int Id,
    ProtoId<KsMinigamePrototype> Type,
    string HostName,
    int MemberCount,
    int MaxPlayers,
    KsMinigamePhase Phase,
    bool Locked,
    List<string> Summary);

/// <summary>An option and its current value; null means random.</summary>
[Serializable, NetSerializable]
public sealed record KsMinigameOptionState(KsMinigameOption Option, string? Value);

/// <param name="Choices">The member's player-scope choices; an absent option is random.</param>
[Serializable, NetSerializable]
public sealed record KsMinigameMemberEntry(NetUserId User, string Name, Dictionary<string, string> Choices);

/// <summary>The viewer's own lobby.</summary>
/// <param name="Status">A line the type shows while the game runs, such as how many players are alive.</param>
/// <param name="Result">How the game ended, once it has.</param>
/// <param name="CannotStart">Why the lobby cannot start now, or null if it can.</param>
[Serializable, NetSerializable]
public sealed record KsMinigameLobbyDetail(
    int Id,
    ProtoId<KsMinigamePrototype> Type,
    NetUserId Host,
    NetUserId You,
    KsMinigamePhase Phase,
    bool Locked,
    int MinPlayers,
    int MaxPlayers,
    List<KsMinigameOptionState> Options,
    List<KsMinigameMemberEntry> Members,
    KsPopupPayload? Status,
    KsPopupPayload? Result,
    KsPopupPayload? CannotStart);
