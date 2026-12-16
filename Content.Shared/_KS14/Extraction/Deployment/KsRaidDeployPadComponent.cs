using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     A pad that sends whoever stands on it into the open raid, after <see cref="DeployDelay"/>. It says when a raid
///         opens, closes and is cleared away. What the round's raids are doing is networked, so a client predicts
///         the pad starting, or refusing, and what it says on examine.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause, Access(typeof(KsSharedRaidDeployPadSystem))]
public sealed partial class KsRaidDeployPadComponent : Component
{
    [DataField]
    public TimeSpan DeployDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     How far the user may step from the pad while it charges; null for any distance.
    /// </summary>
    [DataField]
    public float? DistanceThreshold = 1.5f;

    /// <summary>
    ///     Played to everyone near when someone steps on and the pad starts.
    /// </summary>
    [DataField]
    public SoundSpecifier? ChargeSound;

    /// <summary>
    ///     Played to the user when the pad refuses them.
    /// </summary>
    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     Shown to someone the pad refuses; takes <c>$state</c> (<see cref="KsRaidPadState"/>) and <c>$minutes</c>, until
    ///         <see cref="StateEnd"/>, 0 where there is none.
    /// </summary>
    [DataField]
    public LocId ClosedMessage = "ks-extraction-pad-closed";

    /// <summary>
    ///     Shown to everyone near when someone steps on and the pad starts; takes <c>$user</c>.
    /// </summary>
    [DataField]
    public LocId ChargingMessage = "ks-extraction-pad-charging";

    /// <summary>
    ///     The pad's examine line; takes <c>$state</c> and <c>$minutes</c>, as <see cref="ClosedMessage"/>.
    /// </summary>
    [DataField]
    public LocId ExamineMessage = "ks-extraction-pad-examine";

    /// <summary>
    ///     Shown around every pad when a raid opens.
    /// </summary>
    [DataField]
    public LocId OpenMessage = "ks-extraction-pad-open";

    /// <summary>
    ///     Shown around every pad when the open raid starts to close.
    /// </summary>
    [DataField]
    public LocId ClosingMessage = "ks-extraction-pad-closing";

    /// <summary>
    ///     Shown around every pad when a raid is cleared away.
    /// </summary>
    [DataField]
    public LocId CyclingMessage = "ks-extraction-pad-cycling";

    /// <summary>
    ///     What the round's raids are doing, as the server last saw it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public KsRaidPadState State = KsRaidPadState.Offline;

    /// <summary>
    ///     When the open raid closes (<see cref="KsRaidPadState.Open"/>) or the next one opens
    ///         (<see cref="KsRaidPadState.Waiting"/>); null otherwise.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField, AutoPausedField]
    public TimeSpan? StateEnd;
}

[Serializable, NetSerializable]
public enum KsRaidPadState : byte
{
    /// <summary>
    ///     No extraction round, or no raids left in it.
    /// </summary>
    Offline,

    /// <summary>
    ///     The next raid is being made.
    /// </summary>
    Preparing,

    /// <summary>
    ///     Between raids, with one still to come.
    /// </summary>
    Waiting,

    /// <summary>
    ///     A raid is open: the only state the pad sends anyone in.
    /// </summary>
    Open,

    /// <summary>
    ///     The open raid has timed out and is being purged.
    /// </summary>
    Closing,
}
