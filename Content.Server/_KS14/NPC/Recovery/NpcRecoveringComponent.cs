namespace Content.Server._KS14.NPC.Recovery;

/// <summary>
///     On an NPC only while it is waiting for its meds to work, or holding in cover for a set time. See
///         <see cref="NpcRecoverySystem"/>.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(NpcRecoverySystem))]
public sealed partial class NpcRecoveringComponent : Component
{
    /// <summary>
    ///     When it gives up waiting.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan EndTime;

    /// <summary>
    ///     Whether getting its health back ends it (meds), rather than only <see cref="EndTime"/> (a hold, with nothing to heal it).
    /// </summary>
    [ViewVariables]
    public bool UntilHealed;
}
