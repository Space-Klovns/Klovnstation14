using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// A form that, when autonomous, converts station walls, windows and doors, and remembers those it could not get to.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodWallConversionSystem))]
public sealed partial class KsFloodWallConverterComponent : Component
{
    /// <summary>
    /// What it converts, and into what. The first one that matches a wall decides, so the more particular come first.
    /// </summary>
    [DataField(required: true)]
    public List<KsFloodWallConversion> Conversions = new();

    /// <summary>
    /// How long it ignores a wall it could not get to or work on. Short, as a path can also fail only for a moment. Each
    /// wall it gives up on starts this again for those it is still ignoring.
    /// </summary>
    [DataField]
    public TimeSpan IgnoreDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long it waits for somebody to leave a door it is otherwise done with. A body never does.
    /// </summary>
    [DataField]
    public TimeSpan OccupiedPatience = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Walls it could not get to or work on, and when it may try each again.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> IgnoredWalls = new();
}

/// <summary>
/// A kind of wall, window or door, and what it is converted into. It is of the kind if it passes the whitelist or is one of the
/// prototypes.
/// </summary>
[DataDefinition]
public sealed partial class KsFloodWallConversion
{
    [DataField]
    public EntityWhitelist? Whitelist;

    /// <summary>
    /// What is not of this kind after all.
    /// </summary>
    [DataField]
    public EntityWhitelist? Blacklist;

    /// <summary>
    /// Exact prototypes, for a kind whose variants inherit everything else from it.
    /// </summary>
    [DataField]
    public HashSet<EntProtoId> Prototypes = new();

    /// <summary>
    /// What it is replaced with.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Replacement;

    /// <summary>
    /// How long the work takes the smallest hive. A larger one is faster.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The action that builds the replacement, if the hive must have reached the stage that action needs.
    /// </summary>
    [DataField]
    public EntProtoId? BuildAction;
}
