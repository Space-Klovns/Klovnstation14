using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.Damage;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Maps;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Rule;

public enum KsRaidPhase : byte
{
    Intermission,
    Generating,
    Active,
    Collapsing,
    Finished,
}

/// <summary>
///     One raid of a round: how long it lasts and what it may be made of.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidEntry
{
    [DataField(required: true)]
    public TimeSpan Duration;

    /// <summary>
    ///     One is picked at random.
    /// </summary>
    [DataField(required: true)]
    public List<ProtoId<KsRaidThemePrototype>> Themes = new();

    /// <summary>
    ///     Remaining-time marks, in any order; sorted longest first when the raid starts.
    /// </summary>
    [DataField]
    public List<TimeSpan> Warnings = new();

    /// <summary>
    ///     Generates this raid from this seed, to make the same raid again; from the rule's random seed when unset.
    /// </summary>
    [DataField]
    public int? Seed;
}

/// <summary>
///     The extraction game rule: runs the round's raids one after another, each on a raid map made for it, and ends
///         the round after the last, unless it repeats or does not end rounds. Settings of other areas (scoring, trading) are on their own components on the
///         same entity.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsExtractionRuleSystem), Other = AccessPermissions.Read)]
public sealed partial class KsExtractionRuleComponent : Component
{
    [DataField(required: true)]
    public List<KsRaidEntry> Raids = new();

    /// <summary>
    ///     From the start of the round to the first generation.
    /// </summary>
    [DataField]
    public TimeSpan FirstRaidDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     From a raid map being deleted to the next generation.
    /// </summary>
    [DataField]
    public TimeSpan Intermission = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     How long the purge lasts, from the timer hitting zero to the raid map being deleted.
    /// </summary>
    [DataField]
    public TimeSpan CollapseGrace = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     How long a contractor whose player let go of its living body on the raid map (a disconnect, or ghosting) still counts
    ///         as present for the response and the reinforcements (<c>KsRaidContractorSystem.IsPresent</c>). Zero: not at all.
    /// </summary>
    [DataField]
    public TimeSpan ContractorLeaveGrace = TimeSpan.FromMinutes(2);

    /// <summary>
    ///     Dealt to every living mob on the raid map each <see cref="PurgeDamageInterval"/> of the purge, ignoring
    ///         resistances. Meant to kill within <see cref="CollapseGrace"/>; whoever still has a living body on the map
    ///         when it is deleted dies then.
    /// </summary>
    [DataField]
    public DamageSpecifier PurgeDamage = new();

    [DataField]
    public TimeSpan PurgeDamageInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Null: the round end countdown cvar's default.
    /// </summary>
    [DataField]
    public TimeSpan? RoundEndCountdown;

    /// <summary>
    ///     Spawned on each extraction tile of a raid map. Null: the tiles are picked but nothing stands on them.
    /// </summary>
    [DataField]
    public EntProtoId<KsExtractionPointComponent>? ExtractionPoint;

    /// <summary>
    ///     After the last entry the list starts over, so the raids never run out and the rule never finishes by itself.
    ///         A raid's seed still comes from the index, which keeps counting: every lap makes new maps.
    /// </summary>
    [DataField]
    public bool Repeat;

    /// <summary>
    ///     What finishing means: true ends the round; false ends only this rule, and the round goes on.
    /// </summary>
    [DataField]
    public bool EndsRound = true;

    /// <summary>
    ///     Whether every player spawn while the rule runs is given a raid body (the round is all contractors). False:
    ///         a body is claimed only when it is sent into a raid, so a station's crew can deploy as themselves.
    /// </summary>
    [DataField]
    public bool ClaimAllSpawns = true;

    /// <summary>
    ///     A map loaded as a second station when the rule starts, holding the deploy pad, sell hatch, tally board and
    ///         return points, and the contractor job in late join. Null: the rule uses whatever the admins place on the
    ///         station that is already there. The hub is left standing when the rule ends.
    /// </summary>
    [DataField]
    public ProtoId<GameMapPrototype>? HubMap;

    /// <summary>
    ///     The loaded <see cref="HubMap"/>'s map, or null.
    /// </summary>
    [ViewVariables]
    public EntityUid? HubMapUid;

    /// <summary>
    ///     The hub's station, or null. A player who spawns at it is given a raid body, as the hub's whole crew are
    ///         contractors.
    /// </summary>
    [ViewVariables]
    public EntityUid? HubStationUid;

    /// <summary>
    ///     From a raid that could not be generated to the next generation.
    /// </summary>
    [DataField]
    public TimeSpan FailureRetryDelay;

    /// <summary>
    ///     Set when the rule started beside another extraction rule and ended itself at once, having run nothing.
    /// </summary>
    [ViewVariables]
    public bool Refused;

    /// <summary>
    ///     How many raids opened with nowhere to send a returning contractor, each of which told the admins.
    /// </summary>
    [ViewVariables]
    public int NoReturnAlerts;

    [ViewVariables(VVAccess.ReadOnly)]
    public KsRaidPhase Phase;

    [ViewVariables]
    public int RaidIndex;

    /// <summary>
    ///     The open raid's identity, unique for the server's lifetime: a new one each time a raid opens, across rules and
    ///         re-rolls, never 0. Its loot is stamped with it, and pads and bounties compare it. 0 until the first raid
    ///         opens. <see cref="RaidIndex"/> is only the raid's place in the run.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public int RaidStamp;

    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? RaidMapUid;

    /// <summary>
    ///     Intermission: the next generation. Active: the raid's end. Collapsing: the map's deletion.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan PhaseEnd;

    /// <summary>
    ///     Collapsing: when the purge next deals damage.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan NextPurgeDamage;

    /// <summary>
    ///     Index into <see cref="SortedWarnings"/> of the next one due.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public int NextWarning;

    [ViewVariables(VVAccess.ReadOnly)]
    public List<TimeSpan> SortedWarnings = new();

    [ViewVariables]
    public int BaseSeed;

    [ViewVariables]
    public int RaidsCompleted;

    [ViewVariables]
    public int Extractions;
}
