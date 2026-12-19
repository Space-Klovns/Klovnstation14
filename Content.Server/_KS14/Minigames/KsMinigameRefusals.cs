using Content.Shared._KS14.PopupLocalization;

namespace Content.Server._KS14.Minigames;

/// <summary>The reasons a minigame action is refused or a lobby was closed, as messages the recipient's client formats.</summary>
public static class KsMinigameRefusals
{
    private static readonly LocId DisabledId = "ks-minigames-refused-disabled";
    public static KsPopupMessage Disabled => KsPopupMessage.Create(DisabledId);

    private static readonly LocId NotGhostId = "ks-minigames-refused-not-ghost";
    public static KsPopupMessage NotGhost => KsPopupMessage.Create(NotGhostId);

    private static readonly LocId NotInRoundId = "ks-minigames-refused-not-in-round";
    public static KsPopupMessage NotInRound => KsPopupMessage.Create(NotInRoundId);

    private static readonly LocId AlreadyInLobbyId = "ks-minigames-refused-already-in-lobby";
    public static KsPopupMessage AlreadyInLobby => KsPopupMessage.Create(AlreadyInLobbyId);

    private static readonly LocId TooManyLobbiesId = "ks-minigames-refused-too-many-lobbies";
    public static KsPopupMessage TooManyLobbies => KsPopupMessage.Create(TooManyLobbiesId);

    private static readonly LocId UnknownTypeId = "ks-minigames-refused-unknown-type";
    public static KsPopupMessage UnknownType => KsPopupMessage.Create(UnknownTypeId);

    private static readonly LocId NoSuchLobbyId = "ks-minigames-refused-no-such-lobby";
    public static KsPopupMessage NoSuchLobby => KsPopupMessage.Create(NoSuchLobbyId);

    private static readonly LocId NotInLobbyId = "ks-minigames-refused-not-in-lobby";
    public static KsPopupMessage NotInLobby => KsPopupMessage.Create(NotInLobbyId);

    private static readonly LocId NotHostId = "ks-minigames-refused-not-host";
    public static KsPopupMessage NotHost => KsPopupMessage.Create(NotHostId);

    private static readonly LocId NotGatheringId = "ks-minigames-refused-not-gathering";
    public static KsPopupMessage NotGathering => KsPopupMessage.Create(NotGatheringId);

    private static readonly LocId LockedId = "ks-minigames-refused-locked";
    public static KsPopupMessage Locked => KsPopupMessage.Create(LockedId);

    private static readonly LocId FullId = "ks-minigames-refused-full";
    public static KsPopupMessage Full => KsPopupMessage.Create(FullId);

    private static readonly LocId BadTargetId = "ks-minigames-refused-bad-target";
    public static KsPopupMessage BadTarget => KsPopupMessage.Create(BadTargetId);

    private static readonly LocId NotAdminId = "ks-minigames-refused-not-admin";
    public static KsPopupMessage NotAdmin => KsPopupMessage.Create(NotAdminId);

    private static readonly LocId UnknownOptionId = "ks-minigames-refused-unknown-option";
    public static KsPopupMessage UnknownOption => KsPopupMessage.Create(UnknownOptionId);

    private static readonly LocId InvalidValueId = "ks-minigames-refused-invalid-value";
    public static KsPopupMessage InvalidValue => KsPopupMessage.Create(InvalidValueId);

    private static readonly LocId LimitExceededId = "ks-minigames-refused-limit-exceeded";
    public static KsPopupMessage LimitExceeded => KsPopupMessage.Create(LimitExceededId);

    private static readonly LocId StartFailedId = "ks-minigames-refused-start-failed";
    public static KsPopupMessage StartFailed => KsPopupMessage.Create(StartFailedId);

    private static readonly LocId ClosedIdleId = "ks-minigames-closed-idle";
    public static KsPopupMessage ClosedIdle => KsPopupMessage.Create(ClosedIdleId);

    private static readonly LocId ClosedStartFailedId = "ks-minigames-closed-start-failed";
    public static KsPopupMessage ClosedStartFailed => KsPopupMessage.Create(ClosedStartFailedId);

    private static readonly LocId ClosedByAdminId = "ks-minigames-closed-admin";
    public static KsPopupMessage ClosedByAdmin => KsPopupMessage.Create(ClosedByAdminId);

    private static readonly LocId TooFewPlayersId = "ks-minigames-refused-too-few-players";


    public static KsPopupMessage TooFewPlayers(int min)
        => KsPopupMessage.Create(TooFewPlayersId, ("min", min));

    private static readonly LocId TooManyPlayersId = "ks-minigames-refused-too-many-players";


    public static KsPopupMessage TooManyPlayers(int max)
        => KsPopupMessage.Create(TooManyPlayersId, ("max", max));

    private static readonly LocId UnknownModifierId = "ks-minigames-refused-unknown-modifier";


    public static KsPopupMessage UnknownModifier => KsPopupMessage.Create(UnknownModifierId);

    private static readonly LocId ModifierConflictId = "ks-minigames-refused-modifier-conflict";


    public static KsPopupMessage ModifierConflict(LocId conflictName)
        => KsPopupMessage.Create(ModifierConflictId, ("name", KsPopupMessage.Create(conflictName)));

    private static readonly LocId CreateCooldownId = "ks-minigames-refused-create-cooldown";

    public static KsPopupMessage CreateCooldown(int seconds)
        => KsPopupMessage.Create(CreateCooldownId, ("seconds", seconds));

    private static readonly LocId TypeFullId = "ks-minigames-refused-type-full";

    public static KsPopupMessage TypeFull(int max)
        => KsPopupMessage.Create(TypeFullId, ("max", max));

    private static readonly LocId NotRunningId = "ks-minigames-refused-not-running";
    public static KsPopupMessage NotRunning => KsPopupMessage.Create(NotRunningId);

    private static readonly LocId EndedByAdminId = "ks-minigames-ended-admin";
    public static KsPopupMessage EndedByAdmin => KsPopupMessage.Create(EndedByAdminId);
}
