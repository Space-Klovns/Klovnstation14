using Robust.Shared.Map;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Npc.Coordination;

/// <summary>
/// What the hive has asked an autonomous form to do, and how it chooses that for this form.
/// The hive gives nothing to a form without this.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodCoordinationSystem))]
public sealed partial class KsFloodAssignmentComponent : Component
{
    /// <summary>Whether it is reserved corpses to infect.</summary>
    [DataField]
    public bool SeeksCorpses;

    /// <summary>Whether it shares an enemy to focus on with nearby fighters.</summary>
    [DataField]
    public bool Focuses;

    /// <summary>Whether the hive may have it guard a <see cref="KsFloodNestComponent"/>.</summary>
    [DataField]
    public bool Guards;

    /// <summary>
    /// How it leaves a crowd of its own kind to look for hosts elsewhere. Null for a form that never does.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsFloodForaging? Foraging;

    /// <summary>The enemy shared with nearby fighters.</summary>
    [ViewVariables]
    public EntityUid? Focus;

    /// <summary>The threats this fighter saw for itself in the current pass, from which its focus is picked.</summary>
    public readonly HashSet<EntityUid> VisibleThreats = new();

    /// <summary>The corpse reserved for this infector.</summary>
    [ViewVariables]
    public EntityUid? Corpse;

    /// <summary>The post where this guard waits while there is no enemy.</summary>
    [ViewVariables]
    public EntityCoordinates? GuardPosition;

    /// <summary>The nest it guards, kept through a fight.</summary>
    [ViewVariables]
    public EntityUid? Nest;

    /// <summary>Where it goes to find whoever attacked its nest.</summary>
    [ViewVariables]
    public EntityCoordinates? AlertPosition;

    /// <summary>Where it goes back to, having been led too far from its nest.</summary>
    [ViewVariables]
    public EntityCoordinates? ReturnPosition;

    /// <summary>Whether it has been near its nest since it was called there.</summary>
    [ViewVariables]
    public bool Stationed;

    /// <summary>Whether it is on its way back to its nest.</summary>
    [ViewVariables]
    public bool Returning;

    /// <summary>When it may leave its nest again after breaking off a chase.</summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan ChaseRestEnds;

    /// <summary>The last attack on its nest that it looked into, or gave up on. A copy of the nest's own time.</summary>
    [ViewVariables]
    public TimeSpan AnsweredAlert;

    /// <summary>When it may next be made a guard.</summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan NextGuard;

    /// <summary>Nests it found no way to, and when each may call it again.</summary>
    [ViewVariables, AutoPausedField]
    public Dictionary<EntityUid, TimeSpan> UnreachableNests = new();

    /// <summary>Where this form is going to forage.</summary>
    [ViewVariables]
    public EntityCoordinates? ForagePosition;

    /// <summary>When it gives up on <see cref="ForagePosition"/>.</summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ForageExpiresAt;

    /// <summary>When it may next be sent foraging.</summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextForage;

    /// <summary>How far away threats and corpses are considered.</summary>
    [DataField]
    public float Radius = 8f;

    /// <summary>Added to the squared distance of a corpse that is not humanoid, so humanoids are preferred.</summary>
    [DataField]
    public float NonHumanoidCorpsePenalty = 65f;

    /// <summary>Added to the squared distance of someone in critical condition, so corpses are preferred.</summary>
    [DataField]
    public float CriticalBodyPenalty = 16f;

    /// <summary>Taken off the squared distance of the corpse already assigned, so assignments stay put.</summary>
    [DataField]
    public float CurrentCorpseBonus = 4f;

    /// <summary>How long it leaves guarding to others after finding no way to its post.</summary>
    [DataField]
    public TimeSpan GuardRest = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long a nest it found no way to leaves it alone. Longer than the rest, or the same fighter behind a bolted door
    /// would be called over and over for being the nearest.
    /// </summary>
    [DataField]
    public TimeSpan UnreachableNestDuration = TimeSpan.FromSeconds(90);
}

/// <summary>
/// When a form counts as one too many where it is, and how far it goes from there.
/// </summary>
[DataDefinition]
public sealed partial class KsFloodForaging
{
    /// <summary>How many of its kind may idle in one area, every member of a swarm counted. The rest leave.</summary>
    [DataField(required: true)]
    public int CrowdLimit;

    /// <summary>How many leave together for the same place, every member of a swarm counted.</summary>
    [DataField(required: true)]
    public int GroupSize;

    /// <summary>The radius of an area, in tiles.</summary>
    [DataField]
    public float CrowdRadius = 7f;

    /// <summary>The nearest place it is sent to, in tiles.</summary>
    [DataField]
    public float MinDistance = 15f;

    /// <summary>The furthest place it is sent to, in tiles.</summary>
    [DataField]
    public float MaxDistance = 40f;

    /// <summary>How near the place counts as being there. Must be more than it walks up to.</summary>
    [DataField]
    public float ArrivalRange = 3f;

    /// <summary>How long it may take to get there.</summary>
    [DataField]
    public TimeSpan Timeout = TimeSpan.FromSeconds(90);

    /// <summary>How long it stays put after arriving or giving up, however crowded it is.</summary>
    [DataField]
    public TimeSpan Rest = TimeSpan.FromSeconds(10);
}
