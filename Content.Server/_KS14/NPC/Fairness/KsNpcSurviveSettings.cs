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

    /// <summary>
    ///     How long after a search for cover to break off to found none it does not search again, however hurt it is: it
    ///         fights on meanwhile. Without it the search would run on every replan.
    /// </summary>
    [DataField]
    public TimeSpan CoverSearchRetryTime = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     A lone survivor (<see cref="KsNpcLoneSurvivorSystem"/>): when a friendly NPC with <see cref="KsNpcFairnessComponent"/>
    ///         goes down within this many tiles of it and leaves it no living one within them, it is alone in its fight while
    ///         that lasts. Alone, it never pushes nor closes in on a hostile while a lone retreat is armed, and once nothing
    ///         is in sight it gets to cover and holds there. One that was always on its own is no survivor. Null: never
    ///         alone, and it pushes as any other NPC.
    /// </summary>
    [DataField]
    public float? AloneRange;

    /// <summary>
    ///     How long it stays a lone survivor after the ally went down; then it fights as any other NPC again. Null: for good.
    /// </summary>
    [DataField]
    public TimeSpan? LoneMemory;

    /// <summary>
    ///     The least it holds a corner, alone. Each hold draws a time between this and <see cref="LoneMaxHoldTime"/>.
    /// </summary>
    [DataField]
    public TimeSpan LoneMinHoldTime = TimeSpan.FromSeconds(15);

    /// <summary>
    ///     The most it holds a corner, alone.
    /// </summary>
    [DataField]
    public TimeSpan LoneMaxHoldTime = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     How long after a lone hold it fights from where it stands before it may retreat alone again: without it, a lone NPC
    ///         would retreat and hold for good.
    /// </summary>
    [DataField]
    public TimeSpan LoneRearmTime = TimeSpan.FromSeconds(20);
}
