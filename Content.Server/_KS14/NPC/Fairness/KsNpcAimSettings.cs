namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     How a raid NPC's aim falls short of a machine's (<see cref="KsNpcAimSystem"/>): the first shots of a burst go wide
///         and settle, a target that changes direction is followed late, and a fight it is losing spoils its aim.
///     <para>
///         The tuning lives in the prototypes, which state every field: the defaults of the three mistakes
///             (<see cref="FirstShotSpread"/>, <see cref="TrackLag"/>, <see cref="SuppressedSpread"/>) are none, and the rest
///             only shape a mistake that is set.
///     </para>
/// </summary>
[DataDefinition]
public sealed partial class KsNpcAimSettings
{
    /// <summary>
    ///     The most the first shot of a burst goes off either way; each shot rolls anywhere up to it.
    /// </summary>
    [DataField]
    public Angle FirstShotSpread = Angle.Zero;

    /// <summary>
    ///     Firing without a pause this long tightens <see cref="FirstShotSpread"/> to nothing, evenly.
    /// </summary>
    [DataField]
    public TimeSpan SettleTime = TimeSpan.FromSeconds(0.8);

    /// <summary>
    ///     No shot for this long ends the burst: the next shot is a first shot again. Also how long the NPC can be without
    ///         aiming at its target before its picture of the target's movement starts over.
    /// </summary>
    [DataField]
    public TimeSpan BurstGap = TimeSpan.FromSeconds(0.8);

    /// <summary>
    ///     The time constant of the NPC's picture of how fast its target moves: it follows the target's real velocity by
    ///         this much of the way per this long. A strafe reversed is missed for about this long. Zero follows at once.
    /// </summary>
    [DataField]
    public TimeSpan TrackLag = TimeSpan.Zero;

    /// <summary>
    ///     The extra spread at a full <c>NpcPinnable</c> meter (being shot at), in proportion below it.
    /// </summary>
    [DataField]
    public Angle SuppressedSpread = Angle.Zero;

    /// <summary>
    ///     The range inside which the NPC never misses, as a share of its perception's <c>ProximityRange</c>.
    /// </summary>
    [DataField]
    public float PointBlankShare = 0.5f;

    /// <summary>
    ///     The range inside which it never misses, for an NPC without perception, in tiles.
    /// </summary>
    [DataField]
    public float PointBlankRange = 1.25f;
}
