namespace Content.Shared._KS14.Extraction.Themes;

/// <summary>
///     How a zone's population is kept up over a raid: one group of arrivals per sector (per zone on a map without
///         sectors) every <see cref="Interval"/> while it is below the number the zone planned for it.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneReinforcement
{
    /// <summary>
    ///     The share of the zone's planned NPCs that stand there at the opening; the rest are what arrivals top it up
    ///         to. Entries limited by <see cref="KsRaidNpcEntry.MaxPerRaid"/> always stand at the opening.
    /// </summary>
    [DataField]
    public float OpeningFraction = 0.33f;

    /// <summary>
    ///     Between one arrival and the next in one sector.
    /// </summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     The most NPCs one arrival brings, picked from the zone's uncapped entries by weight (each entry's
    ///         <see cref="KsRaidNpcEntry.Count"/> is ignored).
    /// </summary>
    [DataField]
    public int GroupSize = 2;

    /// <summary>
    ///     No arrivals when the raid has less time than this left.
    /// </summary>
    [DataField]
    public TimeSpan StopBeforeEnd = TimeSpan.FromMinutes(2);

    /// <summary>
    ///     Arrivals stand at least this many tiles from every contractor.
    /// </summary>
    [DataField]
    public float Clearance = 16f;

    /// <summary>
    ///     Arrivals stand where no contractor within this many tiles can see them.
    /// </summary>
    [DataField]
    public float SightRange = 20f;

    /// <summary>
    ///     When no tile is out of sight and clear of every contractor, the next try is this soon.
    /// </summary>
    [DataField]
    public TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Candidate tiles sight-checked for one arrival.
    /// </summary>
    [DataField]
    public int TilesTried = 24;
}
