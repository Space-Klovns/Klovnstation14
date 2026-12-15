namespace Content.Client._KS14.Audio.ContinuousSound;

/// <summary>
///     Marks an emitter whose continuous sounds have something to do: a change to reconcile, a handoff or a fade
///         due. Removed when nothing is due, so a steady loop costs nothing per frame.
/// </summary>
[RegisterComponent]
[Access(typeof(KsContinuousSoundSystem))]
public sealed partial class KsContinuousSoundPendingComponent : Component
{
    /// <summary>
    ///     The networked state changed, or this client predicted a change: plan every sound again.
    /// </summary>
    [ViewVariables]
    public bool Reconcile;

    /// <summary>
    ///     When the next step falls due.
    /// </summary>
    [ViewVariables]
    public TimeSpan? NextAt;
}
