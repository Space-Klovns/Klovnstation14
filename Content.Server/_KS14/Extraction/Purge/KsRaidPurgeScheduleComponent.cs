using System.Threading;

namespace Content.Server._KS14.Extraction.Purge;

/// <summary>
///     On a raid map with a purge clock: which of its sequence's stages have been announced, and which comes next.
///         Raid maps are never saved, so none of this is a <c>[DataField]</c>. Marks, not absolute times: nothing here
///         shifts when the clock's end moves or the map is paused.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidPurgeSystem))]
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
    ///     Cancels the timer that announces <see cref="Next"/>.
    /// </summary>
    public CancellationTokenSource? Timer;
}
