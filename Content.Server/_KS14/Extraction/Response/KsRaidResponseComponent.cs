using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     On the extraction rule entity: when and how the site answers a raid. Once a raid, the first of
///         <see cref="Triggers"/> to fire sets it off: after <see cref="Delay"/> the facility's power is cut (unless it
///         is down already) and a rift opens at each insertion site; after <see cref="TelegraphTime"/> a squad steps
///         out of each and makes for the centre of the facility, which it then holds.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidResponseSystem))]
public sealed partial class KsRaidResponseComponent : Component
{
    /// <summary>
    ///     Any one fires the response. Empty: it only comes when an admin sends it.
    /// </summary>
    [DataField]
    public List<KsRaidResponseTrigger> Triggers = new();

    /// <summary>
    ///     From the trigger to the power cut and the rifts.
    /// </summary>
    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     From the rifts opening to the squads stepping out.
    /// </summary>
    [DataField]
    public TimeSpan TelegraphTime = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     A trigger with less raid time left than this does nothing: no force is sent into a purge.
    /// </summary>
    [DataField]
    public TimeSpan MinRemaining = TimeSpan.FromSeconds(90);

    /// <summary>
    ///     One squad's members, an entry each: a mob, or a spawner that makes exactly one where it stands.
    /// </summary>
    [DataField]
    public List<EntProtoId> Squad = new();

    /// <summary>
    ///     Squads, sent in at bearings this many times round the centre apart.
    /// </summary>
    [DataField]
    public int SquadCount = 2;

    /// <summary>
    ///     Switch the facility's power off as the rifts open, unless it is down already. Players can switch it back on.
    /// </summary>
    [DataField]
    public bool CutPower = true;

    /// <summary>
    ///     Heard by everyone on the raid map when the response cut the power.
    /// </summary>
    [DataField]
    public SoundSpecifier? PowerCutSound;

    /// <summary>
    ///     The facility's announcement as the rifts open (if the rule has a <c>KsRaidAnnouncer</c>). Null: the
    ///         announcer's own sound.
    /// </summary>
    [DataField]
    public SoundSpecifier? AnnouncementSound = new SoundPathSpecifier("/Audio/Misc/notice1.ogg");

    /// <summary>
    ///     Opened at each site for <see cref="TelegraphTime"/>.
    /// </summary>
    [DataField]
    public EntProtoId? Telegraph;

    /// <summary>
    ///     Spawned on each member's tile as it arrives.
    /// </summary>
    [DataField]
    public EntProtoId? ArrivalEffect;

    /// <summary>
    ///     Played once at each site as its squad arrives.
    /// </summary>
    [DataField]
    public SoundSpecifier? ArrivalSound;

    /// <summary>
    ///     Steps from the contractors' insertion tiles a site must be.
    /// </summary>
    [DataField]
    public int MinInsertionDistance = 20;

    /// <summary>
    ///     Tiles (the larger of the two axes) a site keeps from every extraction tile.
    /// </summary>
    [DataField]
    public int ExtractionClearance = 8;

    /// <summary>
    ///     Tiles, in a straight line, a site keeps from every living contractor.
    /// </summary>
    [DataField]
    public float ContractorClearance = 12f;

    /// <summary>
    ///     No living contractor this close may have a clear line to a site.
    /// </summary>
    [DataField]
    public float ContractorSightRange = 20f;

    /// <summary>
    ///     Least angle between two sites, round the centre.
    /// </summary>
    [DataField]
    public Angle MinSeparation = Angle.FromDegrees(120);

    /// <summary>
    ///     How much a room further out from the centre is preferred over one on the right bearing.
    /// </summary>
    [DataField]
    public float RadialWeight = 0.5f;

    /// <summary>
    ///     Tiles (the larger of the two axes) round a site's anchor its members may stand on.
    /// </summary>
    [DataField]
    public int SquadSpread = 3;

    /// <summary>
    ///     Tiles from the centre, in a straight line, at which a squad has arrived.
    /// </summary>
    [DataField]
    public float ArriveRadius = 5f;

    /// <summary>
    ///     How often a squad on its way is told the centre again. Keep it under the squad's own hunt start age, or an
    ///         order goes stale before it is acted on.
    /// </summary>
    [DataField]
    public TimeSpan ReorderInterval = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     A squad not at the centre by then holds where it is.
    /// </summary>
    [DataField]
    public TimeSpan MaxTravelTime = TimeSpan.FromMinutes(4);

    /// <summary>
    ///     Added to every member on arrival, replacing what it has: the core garrison's hearing and home, so they hold
    ///         the centre as it does. Null: they stay wherever their last hunt leaves them.
    /// </summary>
    [DataField]
    public ComponentRegistry? ArrivalComponents;

    /// <summary>
    ///     How often triggers that must be looked for (a contractor's place, the time left) and squads on their way
    ///         are checked.
    /// </summary>
    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(1);
}
