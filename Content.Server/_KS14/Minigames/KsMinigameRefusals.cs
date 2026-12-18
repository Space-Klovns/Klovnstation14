using Content.Shared._KS14.PopupLocalization;

namespace Content.Server._KS14.Minigames;

/// <summary>The reasons a minigame action is refused, as messages the recipient's client formats.</summary>
public static class KsMinigameRefusals
{
    public static KsPopupMessage Disabled => KsPopupMessage.Create("ks-minigames-refused-disabled");
    public static KsPopupMessage NotGhost => KsPopupMessage.Create("ks-minigames-refused-not-ghost");
    public static KsPopupMessage NotInRound => KsPopupMessage.Create("ks-minigames-refused-not-in-round");
    public static KsPopupMessage AlreadyInLobby => KsPopupMessage.Create("ks-minigames-refused-already-in-lobby");
    public static KsPopupMessage TooManyLobbies => KsPopupMessage.Create("ks-minigames-refused-too-many-lobbies");
    public static KsPopupMessage UnknownType => KsPopupMessage.Create("ks-minigames-refused-unknown-type");
    public static KsPopupMessage NoSuchLobby => KsPopupMessage.Create("ks-minigames-refused-no-such-lobby");
    public static KsPopupMessage NotInLobby => KsPopupMessage.Create("ks-minigames-refused-not-in-lobby");
    public static KsPopupMessage NotHost => KsPopupMessage.Create("ks-minigames-refused-not-host");
    public static KsPopupMessage NotGathering => KsPopupMessage.Create("ks-minigames-refused-not-gathering");
    public static KsPopupMessage Locked => KsPopupMessage.Create("ks-minigames-refused-locked");
    public static KsPopupMessage Full => KsPopupMessage.Create("ks-minigames-refused-full");
    public static KsPopupMessage BadTarget => KsPopupMessage.Create("ks-minigames-refused-bad-target");
    public static KsPopupMessage NotAdmin => KsPopupMessage.Create("ks-minigames-refused-not-admin");
    public static KsPopupMessage UnknownOption => KsPopupMessage.Create("ks-minigames-refused-unknown-option");
    public static KsPopupMessage InvalidValue => KsPopupMessage.Create("ks-minigames-refused-invalid-value");
    public static KsPopupMessage LimitExceeded => KsPopupMessage.Create("ks-minigames-refused-limit-exceeded");

    public static KsPopupMessage TooFewPlayers(int min)
        => KsPopupMessage.Create("ks-minigames-refused-too-few-players", ("min", min));

    public static KsPopupMessage TooManyPlayers(int max)
        => KsPopupMessage.Create("ks-minigames-refused-too-many-players", ("max", max));
}
