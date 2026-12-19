using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Minigames;

[Serializable, NetSerializable]
public enum KsMinigamePhase : byte
{
    /// <summary>Players are joining and the host is choosing settings.</summary>
    Gathering,

    /// <summary>The game is running.</summary>
    InGame,

    /// <summary>The game ended and the lobby closes after a short delay.</summary>
    Ending,
}

public enum KsMinigameLeaveReason : byte
{
    Left,
    Kicked,
    Disconnected,
    /// <summary>The player took control of something other than a ghost before the game started.</summary>
    NotGhost,
    /// <summary>Removed by an admin.</summary>
    Admin,
}

public enum KsMinigameCloseReason : byte
{
    /// <summary>The last member left.</summary>
    Empty,
    /// <summary>The lobby never started in time.</summary>
    Idle,
    /// <summary>The game ended and the end delay passed.</summary>
    Ended,
    /// <summary>The type could not set the game up after <c>KsMinigameStartedEvent</c>.</summary>
    StartFailed,
    RoundRestart,
    /// <summary>Closed by an admin.</summary>
    Admin,
}
