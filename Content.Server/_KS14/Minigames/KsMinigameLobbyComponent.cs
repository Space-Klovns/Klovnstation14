using Content.Server._KS14.Minigames.Modifiers;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames;

/// <summary>
///     One minigame lobby, on a server-only entity in nullspace. The type's own state goes on the same entity, in
///         components of its own, spawned from <see cref="KsMinigamePrototype.LobbyEntity"/>.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsMinigameLobbySystem), typeof(KsMinigameCountdownSystem), typeof(KsMinigameOptionsSystem), typeof(KsMinigameModifierSystem))]
public sealed partial class KsMinigameLobbyComponent : Component
{
    /// <summary>The id players see and name in messages.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public int Id;

    [ViewVariables(VVAccess.ReadOnly)]
    public ProtoId<KsMinigamePrototype> Minigame;

    [ViewVariables(VVAccess.ReadOnly)]
    public NetUserId Host;

    /// <summary>In join order. The host is always a member.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public List<NetUserId> Members = new();

    [ViewVariables(VVAccess.ReadOnly)]
    public KsMinigamePhase Phase;

    /// <summary>No new joins. Only meaningful while gathering.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Locked;

    /// <summary>Host-scope option id to chosen value. An absent key is random.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<string, string> Settings = new();

    /// <summary>Player-scope choices per member, with the same rule as <see cref="Settings"/>.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<NetUserId, Dictionary<string, string>> Choices = new();

    /// <summary>A line the type shows in the window while the game runs.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public KsPopupMessage? Status;

    /// <summary>How the game ended.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public KsPopupMessage? Result;

    /// <summary>Members who are ready. Only meaningful while gathering.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public HashSet<NetUserId> Ready = new();

    /// <summary>Selected modifiers and their slider values (1 for a toggle). Host-chosen while gathering.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<ProtoId<KsMinigameModifierPrototype>, float> Modifiers = new();

    /// <summary>When the game starts by itself; null while no countdown runs.</summary>
    [DataField, AutoPausedField]
    public TimeSpan? StartAt;

    /// <summary>The host pressed Start: readiness no longer cancels the countdown.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool StartForced;

    /// <summary>The Nth match of this lobby's minigame started this round, for messages.</summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public int MatchNumber;

    /// <summary>When a lobby that never started closes.</summary>
    [DataField, AutoPausedField]
    public TimeSpan IdleCloseAt;

    /// <summary>When an ended lobby closes; null until the game ends.</summary>
    [DataField, AutoPausedField]
    public TimeSpan? CloseAt;
}
