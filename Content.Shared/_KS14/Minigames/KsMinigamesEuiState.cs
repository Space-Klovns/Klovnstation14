using Content.Shared._KS14.Minigames.Modifiers;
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
    Dictionary<ProtoId<KsMinigamePrototype>, KsMinigameCreateBlock> createBlocks,
    bool isAdmin) : EuiStateBase
{
    public List<ProtoId<KsMinigamePrototype>> Types = types;
    public List<KsMinigameLobbyEntry> Lobbies = lobbies;

    /// <summary>The lobby the viewer is in, or null for the browser.</summary>
    public KsMinigameLobbyDetail? Own = own;

    /// <summary>Why the viewer cannot create a lobby, or null if they can.</summary>
    public KsPopupPayload? CannotCreate = cannotCreate;

    /// <summary>The types the viewer cannot create a lobby of right now, and why; absent means they can.</summary>
    public Dictionary<ProtoId<KsMinigamePrototype>, KsMinigameCreateBlock> CreateBlocks = createBlocks;

    public bool IsAdmin = isAdmin;
}

/// <summary>Why a type cannot be created by the viewer: its lobby limit is reached, or they must wait.</summary>
/// <param name="Full">The type's open lobbies are at its limit.</param>
/// <param name="AvailableAt">Server <c>CurTime</c> at which the viewer's cooldown for the type ends; the client counts down to it with its own <c>IGameTiming.CurTime</c>.</param>
[Serializable, NetSerializable]
public sealed record KsMinigameCreateBlock(bool Full, TimeSpan? AvailableAt);

/// <summary>One row of the lobby list.</summary>
/// <param name="Summary">Locale ids of the chosen values of options shown in the browser.</param>
/// <param name="ModifierCount">The number of selected modifiers, for the "N modifiers" tag.</param>
[Serializable, NetSerializable]
public sealed record KsMinigameLobbyEntry(
    int Id,
    ProtoId<KsMinigamePrototype> Type,
    string HostName,
    int MemberCount,
    int MaxPlayers,
    KsMinigamePhase Phase,
    bool Locked,
    List<string> Summary,
    int ModifierCount);

/// <summary>An option and its current value; null means random.</summary>
[Serializable, NetSerializable]
public sealed record KsMinigameOptionState(KsMinigameOption Option, string? Value);

/// <param name="Choices">The member's player-scope choices; an absent option is random.</param>
/// <param name="Ready">Whether the member is ready to start; only meaningful while gathering.</param>
[Serializable, NetSerializable]
public sealed record KsMinigameMemberEntry(NetUserId User, string Name, Dictionary<string, string> Choices, bool Ready);

/// <summary>The viewer's own lobby.</summary>
/// <param name="Status">A line the type shows while the game runs, such as how many players are alive.</param>
/// <param name="Result">How the game ended, once it has.</param>
/// <param name="CannotStart">Why the lobby cannot start now, or null if it can.</param>
/// <param name="StartAt">Server <c>CurTime</c> at which the game starts; the client counts down to it with its own <c>IGameTiming.CurTime</c>.</param>
/// <param name="StartForced">The host pressed Start, so readiness no longer cancels the countdown.</param>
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
    KsPopupPayload? CannotStart,
    TimeSpan? StartAt,
    bool StartForced,
    Dictionary<ProtoId<KsMinigameModifierPrototype>, float> Modifiers);
