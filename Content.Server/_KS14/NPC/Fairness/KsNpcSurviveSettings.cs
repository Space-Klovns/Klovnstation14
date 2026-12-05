namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     How a raid NPC looks after itself (<see cref="KsNpcSurviveSystem"/>): hurt badly enough, it breaks off to cover and holds
///         there for a while, then fights again, and does not break off again straight away.
/// </summary>
[DataDefinition]
public sealed partial class KsNpcSurviveSettings
{
    /// <summary>
    ///     Breaks off once its damage is at least this share of its critical threshold, from 0 to 1.
    /// </summary>
    [DataField]
    public float BreakOffFraction = 0.5f;

    /// <summary>
    ///     The least it holds in cover once broken off. Each break-off draws a time between this and
    ///         <see cref="MaxHoldTime"/>.
    /// </summary>
    [DataField]
    public TimeSpan MinHoldTime = TimeSpan.FromSeconds(15);

    /// <summary>
    ///     The most it holds in cover once broken off.
    /// </summary>
    [DataField]
    public TimeSpan MaxHoldTime = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     How long it fights after a hold before it may break off again, however hurt it is: without it, still hurt, it would
    ///         peek out and duck back for good.
    /// </summary>
    [DataField]
    public TimeSpan RearmTime = TimeSpan.FromSeconds(25);

    /// <summary>
    ///     How far from where it stands it looks for cover to break off to, for an HTN that asks
    ///         (<c>GetBreakOffCoverRangeOperator</c>: the raid scavengers'). Null: the search's own reach in the HTN. The
    ///         operatives break off by their ordinary retreat, whose reach is their blackboard's.
    /// </summary>
    [DataField]
    public float? CoverRange;
}
