namespace Content.Server._KS14.Extraction.Purge;

/// <summary>
///     On a raid map with a purge clock: which of its sequence's stages have been announced, and which comes next.
///         Raid maps are never saved, so none of this is a <c>[DataField]</c>. The next stage's time is absolute and
///         <c>AutoPausedField</c>, so a paused map delays it by as long as it was paused.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidPurgeSystem))]
public sealed partial class KsRaidPurgeScheduleComponent : Component
{
    /// <summary>
    ///     The <c>Remaining</c> of each stage that has been announced. Keyed by the mark, not an index, so a reloaded
    ///         sequence cannot point it at the wrong stage.
    /// </summary>
    [ViewVariables]
    public HashSet<TimeSpan> Announced = new();

    /// <summary>
    ///     The mark of the next stage to announce, which the time left has yet to reach; null if there is none.
    /// </summary>
    [ViewVariables]
    public TimeSpan? Next;

    /// <summary>
    ///     When <see cref="Next"/> is announced; compared with the time in <c>Update</c>. Null if there is none.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan? NextTime;
}
