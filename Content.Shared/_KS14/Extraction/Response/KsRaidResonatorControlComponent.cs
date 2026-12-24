using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Response;

/// <summary>
///     What the resonator damping control is doing: nothing, being worked towards an early purge, or running one.
/// </summary>
[Serializable, NetSerializable]
public enum KsRaidResonatorControlStage : byte
{
    Idle,
    WindingUp,
    Running,
}

[Serializable, NetSerializable]
public enum KsRaidResonatorControlVisuals : byte
{
    Stage,
}

[Serializable, NetSerializable]
public enum KsRaidResonatorControlVisualLayers : byte
{
    Screen,
}

/// <summary>
///     The console in a raid's core at which the Redacted bring the purge forward (<c>KsRaidOverrideSystem</c> runs it; this
///         is only what it shows and what a contractor can do at it). Indestructible by being given no way to break. While
///         the override winds up or runs, a contractor can use it to stop it, if none of the Redacted's crew stands near.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
[Access(typeof(KsSharedRaidResonatorControlSystem))]
public sealed partial class KsRaidResonatorControlComponent : Component
{
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsRaidResonatorControlStage Stage;

    /// <summary>
    ///     While winding up, when it completes if the crew keep at it.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan WindUpEnd;

    /// <summary>
    ///     While running, when the purge comes: the rule's end time, which it mirrors. Not shifted by a pause of this console's map, as the
    ///         rule isn't paused with it.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan PurgeEnd;

    /// <summary>
    ///     One of the Redacted's crew stands near enough to keep a contractor from stopping the override. Only the server
    ///         knows where the crew are, so it sets this and networks it, and both sides refuse a contractor by it: the
    ///         client predicts the refusal instead of a do-after the server would cancel.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool Defended;

    /// <summary>
    ///     How long a contractor works at the console to stop the override.
    /// </summary>
    [DataField]
    public TimeSpan AbortDelay = TimeSpan.FromSeconds(10);

    [DataField]
    public SoundSpecifier? DeniedSound = new SoundPathSpecifier("/Audio/Machines/custom_deny.ogg");

    [DataField]
    public LocId StartAbortLine = "ks-extraction-resonator-control-start-abort";

    [DataField]
    public LocId DefendedLine = "ks-extraction-resonator-control-defended";

    [DataField]
    public LocId NothingToAbortLine = "ks-extraction-resonator-control-idle-use";

    [DataField]
    public LocId ExamineIdle = "ks-extraction-resonator-control-examine-idle";

    [DataField]
    public LocId ExamineWindingUp = "ks-extraction-resonator-control-examine-winding-up";

    [DataField]
    public LocId ExamineRunning = "ks-extraction-resonator-control-examine-running";
}

/// <summary>
///     A contractor working at the console until the override stops.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidResonatorAbortDoAfterEvent : SimpleDoAfterEvent;

/// <summary>
///     A contractor has worked at the console until the override should stop, and the console was not defended. Raised on the console, on both
///         sides: only the server's override system answers it.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidResonatorAbortRequestedEvent(EntityUid User);
