namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     How an NPC that is always on its own behaves (<see cref="KsNpcSoloSystem"/>): defensive and strategic rather than a
///         pusher. Solo means no living friendly NPC with <see cref="KsNpcFairnessComponent"/> within
///         <see cref="CompanyRange"/>. A solo NPC takes cover that keeps a line of fire to a hostile it sees instead of walking
///         in, gives ground when the hostile closes within <see cref="FallBackRange"/>, checks where it lost one only if that
///         is near, and otherwise sets up watching the way in. Null settings on the component: it fights as it always has.
/// </summary>
[DataDefinition]
public sealed partial class KsNpcSoloSettings
{
    /// <summary>
    ///     How near a living friendly NPC with <see cref="KsNpcFairnessComponent"/> must be to give it company, in tiles.
    /// </summary>
    [DataField]
    public float CompanyRange = 10f;

    /// <summary>
    ///     How far from where it stands it looks for cover with a line of fire, for a spot to fall back to, and for a place to
    ///         watch from.
    /// </summary>
    [DataField]
    public float CoverRange = 8f;

    /// <summary>
    ///     How long after looking for cover to fight from it does not look again, found or not.
    /// </summary>
    [DataField]
    public TimeSpan CoverInterval = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     A hostile in sight this close, in tiles, is pressing it: it gives ground to the next cover further from it.
    /// </summary>
    [DataField]
    public float FallBackRange = 4f;

    /// <summary>
    ///     How long after giving ground it does not do so again.
    /// </summary>
    [DataField]
    public TimeSpan FallBackInterval = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     A hostile it has lost sight of, last seen this close to it in tiles, is gone to look for; farther, it is not chased
    ///         but watched for.
    /// </summary>
    [DataField]
    public float CheckRange = 7f;

    /// <summary>
    ///     How long after losing sight of a hostile it still counts as lost, for the check or the watch.
    /// </summary>
    [DataField]
    public TimeSpan LostMaxAge = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     The least it watches the way in. Each watch draws a time between this and <see cref="AmbushMaxHoldTime"/>.
    /// </summary>
    [DataField]
    public TimeSpan AmbushMinHoldTime = TimeSpan.FromSeconds(15);

    /// <summary>
    ///     The most it watches the way in.
    /// </summary>
    [DataField]
    public TimeSpan AmbushMaxHoldTime = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     How long after a watch before it may set up another.
    /// </summary>
    [DataField]
    public TimeSpan AmbushRearmTime = TimeSpan.FromSeconds(20);
}
