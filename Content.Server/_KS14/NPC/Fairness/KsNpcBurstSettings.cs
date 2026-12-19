namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Trigger discipline for a raid NPC (<see cref="KsNpcBurstSystem"/>): at range it fires a few rounds, then lets go of
///         the trigger for a moment, rather than emptying the magazine at the gun's full rate. Closer than
///         <see cref="MinRange"/> it fires as it always has. Having the settings is what turns bursts on
///         (<c>KsNpcFairnessComponent.Burst</c> is null for none). A range the wrong way round (<see cref="MinRounds"/> above
///         <see cref="MaxRounds"/>, <see cref="MinPause"/> above <see cref="MaxPause"/>) is an error logged when the NPC is made.
/// </summary>
[DataDefinition]
public sealed partial class KsNpcBurstSettings
{
    /// <summary>
    ///     The distance to the target, in tiles, from which it fires in bursts. Closer, it holds the trigger.
    /// </summary>
    [DataField]
    public float MinRange = 2f;

    /// <summary>
    ///     The fewest rounds in a burst, at least one. Each burst draws a count between this and <see cref="MaxRounds"/>.
    /// </summary>
    [DataField]
    public int MinRounds = 3;

    /// <summary>
    ///     The most rounds in a burst.
    /// </summary>
    [DataField]
    public int MaxRounds = 4;

    /// <summary>
    ///     The least it waits between bursts. Each pause draws a time between this and <see cref="MaxPause"/>. A pause longer
    ///         than the aim settings' <c>BurstGap</c> also makes the next burst's first shot go wide again.
    /// </summary>
    [DataField]
    public TimeSpan MinPause = TimeSpan.FromSeconds(0.7);

    /// <summary>
    ///     The most it waits between bursts.
    /// </summary>
    [DataField]
    public TimeSpan MaxPause = TimeSpan.FromSeconds(1.4);
}
