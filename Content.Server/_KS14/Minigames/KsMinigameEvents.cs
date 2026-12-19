using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Network;

namespace Content.Server._KS14.Minigames;

// Hooks a minigame type subscribes to, directed at the lobby entity (subscribe with the type's own component).

/// <summary>Pure: the type adds the options it offers, given the host settings chosen so far.</summary>
[ByRefEvent]
public record struct KsGetMinigameOptionsEvent(IReadOnlyDictionary<string, string> Settings, List<KsMinigameOption> Options);

/// <summary>
///     Pure: starts at the prototype's limits. Handlers narrow them, with writes that commute
///         (<c>Min = Math.Max</c>, <c>Max = Math.Min</c>).
/// </summary>
[ByRefEvent]
public record struct KsGetMinigamePlayerLimitsEvent(IReadOnlyDictionary<string, string> Settings, int Min, int Max);

/// <summary>Pure: anything else that blocks a start. Set <see cref="Cancelled"/> and give a <see cref="Reason"/>.</summary>
[ByRefEvent]
public record struct KsMinigameCanStartEvent(bool Cancelled, KsPopupMessage? Reason);

/// <summary>
///     The game is about to start, before the unset options are rolled. A type may set an option it can choose better
///         than a roll, through <see cref="KsMinigameOptionsSystem.SetSetting"/>.
/// </summary>
[ByRefEvent]
public record struct KsMinigameStartingEvent;

/// <summary>
///     The game starts. The phase is already <see cref="KsMinigamePhase.InGame"/> and random options are resolved. A type
///         that cannot set up closes the lobby with <see cref="KsMinigameCloseReason.StartFailed"/>.
/// </summary>
[ByRefEvent]
public record struct KsMinigameStartedEvent;

/// <summary>A member is gone. In game this is how a type learns that a player left, was kicked or disconnected.</summary>
[ByRefEvent]
public record struct KsMinigameMemberLeftEvent(NetUserId User, KsMinigameLeaveReason Reason, KsMinigamePhase Phase);

/// <summary>The lobby is closing: return minds, delete maps. Raised once, before the lobby is queued for deletion.</summary>
[ByRefEvent]
public record struct KsMinigameClosingEvent(KsMinigameCloseReason Reason);

/// <summary>Broadcast after any change a lobby window may show.</summary>
[ByRefEvent]
public record struct KsMinigameLobbiesChangedEvent;

/// <summary>Broadcast once when a player opens a lobby, before it is shown to anyone.</summary>
[ByRefEvent]
public record struct KsMinigameLobbyCreatedEvent(Entity<KsMinigameLobbyComponent> Lobby);

/// <summary>
///     An admin ends the running game now. The type ends it as it would on its own time limit, with no winner; a type
///         that does not handle it is ended with a generic result.
/// </summary>
[ByRefEvent]
public record struct KsMinigameEndRequestedEvent;
