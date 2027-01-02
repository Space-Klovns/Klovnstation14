using Robust.Shared.Map;

namespace Content.Server._KS14.Flood.Npc.Coordination;

/// <summary>
/// Something the hive posts idle fighters around: an overseer or a growth. How many each gets is decided for all nests
/// together, so that a few fighters are not spread evenly over what matters and what doesn't.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsFloodCoordinationSystem))]
public sealed partial class KsFloodNestComponent : Component
{
    /// <summary>How much its guards matter next to those of other nests, when there are not enough for all.</summary>
    [DataField]
    public float Importance = 1f;

    /// <summary>How many guards it wants while nothing threatens it.</summary>
    [DataField]
    public int Guards = 1;

    /// <summary>How many guards it wants for a while after it or a guard of it was hurt.</summary>
    [DataField]
    public int AlarmedGuards = 3;

    /// <summary>How many times more its guards matter while it is alarmed.</summary>
    [DataField]
    public float AlarmedImportance = 2f;

    /// <summary>How long it stays alarmed after the last time.</summary>
    [DataField]
    public TimeSpan AlarmDuration = TimeSpan.FromSeconds(60);

    /// <summary>How long guards go looking for an attacker after it last did harm.</summary>
    [DataField]
    public TimeSpan AlertDuration = TimeSpan.FromSeconds(15);

    /// <summary>How many steps away from it guards may be posted.</summary>
    [DataField]
    public int PostRange = 5;

    /// <summary>How many steps out the ways to it are followed, to find where an attack would come in.</summary>
    [DataField]
    public int ApproachRange = 14;

    /// <summary>How many steps away a fighter may be called from.</summary>
    [DataField]
    public int RecruitRange = 40;

    /// <summary>How far from it a guard chases an enemy, in tiles, before it goes back.</summary>
    [DataField]
    public float ChaseRange = 12f;

    /// <summary>The same while alarmed, which is also how near an attacker must be for guards to go after it.</summary>
    [DataField]
    public float AlarmedChaseRange = 18f;

    /// <summary>
    /// How long a guard that broke off a chase stays by its nest rather than set off again, unless an enemy comes within
    /// the chase range. Starts over while it still sees one.
    /// </summary>
    [DataField]
    public TimeSpan ChaseRest = TimeSpan.FromSeconds(10);

    /// <summary>How often the posts are worked out again, as walls and doors change.</summary>
    [DataField]
    public TimeSpan LayoutInterval = TimeSpan.FromSeconds(20);

    /// <summary>How long it waits after finding too few fighters in reach before it looks again.</summary>
    [DataField]
    public TimeSpan RecruitInterval = TimeSpan.FromSeconds(10);

    /// <summary>Where its guards stand, the most useful post first. Tiles of the grid it is on.</summary>
    [ViewVariables]
    public readonly List<Vector2i> Posts = new();

    /// <summary>The grid and tile it was on when <see cref="Posts"/> was worked out.</summary>
    [ViewVariables]
    public (EntityUid Grid, Vector2i Tile)? LaidOutAt;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextLayout;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextRecruit;

    [ViewVariables, AutoPausedField]
    public TimeSpan AlarmedUntil;

    /// <summary>When <see cref="AlertPosition"/> was last reported.</summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan AlertedAt;

    /// <summary>Where the last attacker was, on the nest's own grid.</summary>
    [ViewVariables]
    public EntityCoordinates? AlertPosition;

    /// <summary>The guard that stays while the others go after an attacker. Null while there is none to go after.</summary>
    [ViewVariables]
    public EntityUid? Keeper;

    /// <summary>How many guards it could use, whether or not there are any to spare.</summary>
    [ViewVariables]
    public int Wanted;

    /// <summary>How many guards it gets out of those there are, decided anew each pass.</summary>
    [ViewVariables]
    public int Quota;

    /// <summary>Its guards, gathered anew each pass.</summary>
    [ViewVariables]
    public readonly List<Entity<KsFloodAssignmentComponent>> Assigned = new();
}
