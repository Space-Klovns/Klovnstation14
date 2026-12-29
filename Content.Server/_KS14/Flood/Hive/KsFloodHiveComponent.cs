using Content.Shared._KS14.Flood;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// What the whole Flood shares this round, on a nullspace entity that is spawned once there is something to remember.
/// </summary>
/// <seealso cref="KsFloodHiveSystem.GetState"/>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsFloodHiveSystem))]
public sealed partial class KsFloodHiveComponent : Component
{
    /// <summary>
    /// How often the hive hands out targets, corpses and guard posts to its autonomous forms.
    /// </summary>
    [DataField]
    public TimeSpan CoordinationInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// The largest share of its autonomous fighters that guard nests, rounded up. The others look for hosts.
    /// </summary>
    [DataField]
    public float MaxGuardShare = 0.5f;

    /// <summary>
    /// Whether a player has joined the Flood this round.
    /// </summary>
    [DataField]
    public bool OutbreakStarted;

    /// <summary>
    /// Players already greeted into the Flood. Not saved, as it means nothing outside the round it was filled in.
    /// </summary>
    [Access(typeof(KsFloodObjectiveSystem))]
    public readonly HashSet<NetUserId> GreetedPlayers = new();

    /// <summary>
    /// Hosts converted this round, by players and autonomous forms alike.
    /// </summary>
    [DataField]
    public int InfectedHosts;

    /// <summary>
    /// The highest infestation stage reached, 0 being none. Losing carpet does not lower it.
    /// </summary>
    [DataField]
    public int Stage;

    /// <summary>
    /// What each stage takes, from stage 1 upwards.
    /// </summary>
    [DataField(required: true)]
    public List<KsFloodStage> Stages = new();

    /// <summary>
    /// How many autonomous infectors may live at once, and separately how many other autonomous forms.
    /// </summary>
    [DataField]
    public int PopulationCap = 30;

    /// <summary>
    /// How many times faster than the smallest hive the largest one converts walls, windows and doors.
    /// </summary>
    [DataField]
    public float MaxConversionSpeed = 3f;

    /// <summary>
    /// Living carpet tiles at which the hive converts at <see cref="MaxConversionSpeed"/>. Rises evenly until then.
    /// </summary>
    [DataField]
    public int MaxConversionSpeedCarpet = 300;

    /// <summary>
    /// How carpet converts the doors beside it.
    /// </summary>
    [DataField(required: true)]
    public KsFloodDoorDigestion DoorDigestion = new();

    /// <summary>
    /// Who the announcement of a new stage is signed by.
    /// </summary>
    [DataField(required: true)]
    public LocId AlertSender;

    /// <summary>
    /// When the hive recovers from losing its overseer. No form can lead before then.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan RecoverAt;

    /// <summary>
    /// How long the hive takes to recover from losing its overseer.
    /// </summary>
    [DataField]
    public TimeSpan RecoveryTime = TimeSpan.FromMinutes(4);

    /// <summary>
    /// How long members reel when the overseer dies.
    /// </summary>
    [DataField]
    public TimeSpan RecoilTime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Movement speed multiplier of members until the hive recovers.
    /// </summary>
    [DataField]
    public float SeveredSpeedModifier = 2f / 3f;

    /// <summary>
    /// The overseer's directive, or empty when none was set.
    /// </summary>
    [DataField]
    public string Directive = string.Empty;

    /// <summary>
    /// When the directive may next be changed.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextDirective;

    /// <summary>
    /// The least time between two changes of the directive.
    /// </summary>
    [DataField]
    public TimeSpan DirectiveCooldown = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Played loud to every player of the Flood alone when the hive loses its overseer. Nothing else of the Flood uses it.
    /// </summary>
    [DataField]
    public SoundSpecifier OverseerLostSound = KsFloodSounds.Path("/Audio/Effects/demon_dies.ogg", volume: 4f, pitch: 0.7f);

    /// <summary>
    /// The colour of the chat line that tells the Flood that it lost its overseer.
    /// </summary>
    [DataField]
    public Color OverseerLostColor = Color.FromHex("#D45CFF");

    /// <summary>
    /// Heard by a player joining the Flood for the first time in a round.
    /// </summary>
    [DataField]
    public SoundSpecifier JoinSound = KsFloodSounds.Path("/Audio/_KS14/Flood/join.ogg");
}

/// <summary>
/// How carpet turns the doors beside it into the Flood's own.
/// </summary>
[DataDefinition]
public sealed partial class KsFloodDoorDigestion
{
    /// <summary>
    /// The doors it works on.
    /// </summary>
    [DataField(required: true)]
    public EntityWhitelist? Whitelist;

    /// <summary>
    /// Those among them that it leaves alone.
    /// </summary>
    [DataField]
    public EntityWhitelist? Blacklist;

    /// <summary>
    /// What a door is replaced with.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Replacement;

    /// <summary>
    /// How long a door takes the smallest hive. A larger one is faster.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How often the doors are looked at.
    /// </summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(10);
}

/// <summary>
/// One infestation stage. Either threshold is enough to reach it.
/// </summary>
[DataDefinition]
public sealed partial class KsFloodStage
{
    /// <summary>
    /// Carpet tiles that reach this stage.
    /// </summary>
    [DataField(required: true)]
    public int Carpet;

    /// <summary>
    /// Converted hosts that reach this stage.
    /// </summary>
    [DataField(required: true)]
    public int InfectedHosts;

    /// <summary>
    /// What a station is told when its infestation reaches this stage.
    /// </summary>
    [DataField(required: true)]
    public LocId Announcement;

    /// <summary>
    /// The color of <see cref="Announcement"/>.
    /// </summary>
    [DataField(required: true)]
    public Color AnnouncementColor;
}
