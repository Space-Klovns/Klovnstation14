using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     A pad that sends whoever stands on it into the open raid, after <see cref="DeployDelay"/>. It says when a raid
///         opens, closes and is cleared away. What the round's raids are doing is networked, so a client predicts
///         the pad starting, or refusing, and what it says on examine.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause, Access(typeof(SharedKsRaidDeployPadSystem))]
public sealed partial class KsRaidDeployPadComponent : Component
{
    [DataField]
    public TimeSpan DeployDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     Played to everyone near when someone steps on and the pad starts.
    /// </summary>
    [DataField]
    public SoundSpecifier? ChargeSound;

    /// <summary>
    ///     Played when the pad refuses someone.
    /// </summary>
    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     What the round's raids are doing, as the server last saw it.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public KsRaidPadState State = KsRaidPadState.Offline;

    /// <summary>
    ///     When the open raid closes (<see cref="KsRaidPadState.Open"/>) or the next one opens
    ///         (<see cref="KsRaidPadState.Waiting"/>); null otherwise.
    /// </summary>
    [ViewVariables, AutoNetworkedField, AutoPausedField]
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
