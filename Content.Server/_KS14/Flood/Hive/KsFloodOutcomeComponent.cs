using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// How the outbreak is going for the crew, kept on the hive entity.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodOutcomeSystem))]
public sealed partial class KsFloodOutcomeComponent : Component
{
    /// <summary>
    /// How often the outcome is looked at.
    /// </summary>
    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// When the outcome is next looked at.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextCheck;

    /// <summary>
    /// The living crew that a round must have had at once for the Flood to call the shuttle. Keeps a few
    /// forms on a near-empty server from calling it at once. A takeover only needs there to have been any crew.
    /// </summary>
    [DataField]
    public int MinimumCrew = 10;

    /// <summary>
    /// Whether only an outbreak that a game rule started can end the round in a takeover. Forms that an admin spawned
    /// then never do.
    /// </summary>
    [DataField]
    public bool TakeoverNeedsRule = true;

    /// <summary>
    /// Whether a game rule started this outbreak.
    /// </summary>
    [DataField]
    public bool FromRule;

    /// <summary>
    /// The most living crew seen at once since the outbreak began.
    /// </summary>
    [DataField]
    public int PeakCrew;

    /// <summary>
    /// Whether the shuttle was already called because of the Flood. The crew may recall it, and it isn't called again.
    /// </summary>
    [DataField]
    public bool EvacuationCalled;

    /// <summary>
    /// How long there must be no crew alive before the round ends in a takeover.
    /// </summary>
    [DataField]
    public TimeSpan TakeoverDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// When the last of the crew was found gone. Null while there is any, or nothing to take the station over.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? CrewGoneSince;

    /// <summary>
    /// Whether the round was ended because the Flood left no crew alive.
    /// </summary>
    [DataField]
    public bool TookOver;

    /// <summary>
    /// How long there must be nothing left of the Flood before the station is told so.
    /// </summary>
    [DataField]
    public TimeSpan AllClearDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// When the last of the Flood was found gone. Null while there is any.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? GoneSince;

    /// <summary>
    /// Whether the all-clear was given since there last was any Flood.
    /// </summary>
    [DataField]
    public bool AllClearGiven;

    /// <summary>
    /// What the stations that were warned are told once the Flood is gone.
    /// </summary>
    [DataField(required: true)]
    public LocId AllClearAnnouncement;

    /// <summary>
    /// The color of <see cref="AllClearAnnouncement"/>.
    /// </summary>
    [DataField]
    public Color AllClearColor = Color.LightGreen;

    /// <summary>
    /// The reason given for calling the shuttle.
    /// </summary>
    [DataField(required: true)]
    public LocId EvacuationReason;
}
