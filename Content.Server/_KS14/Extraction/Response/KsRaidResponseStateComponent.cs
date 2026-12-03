namespace Content.Server._KS14.Extraction.Response;

public enum KsRaidResponsePhase : byte
{
    /// <summary>
    ///     Waiting for a trigger.
    /// </summary>
    Armed,

    /// <summary>
    ///     Set off; the power cut and the rifts come at <see cref="KsRaidResponseStateComponent.OpenAt"/>.
    /// </summary>
    Triggered,

    /// <summary>
    ///     The rifts are open; the squads arrive at <see cref="KsRaidResponseStateComponent.ArriveAt"/>.
    /// </summary>
    Inbound,

    /// <summary>
    ///     The squads are on the map, on their way to the centre.
    /// </summary>
    Deployed,

    /// <summary>
    ///     Every squad has reached the centre, settled, or is gone.
    /// </summary>
    Holding,

    /// <summary>
    ///     No response this raid: it came too late, or the raid ended first.
    /// </summary>
    Off,
}

/// <summary>
///     What happened to the power when the response opened its rifts.
/// </summary>
public enum KsRaidResponsePowerCut : byte
{
    /// <summary>
    ///     Not asked to, or the map has no plant to switch.
    /// </summary>
    None,

    /// <summary>
    ///     It was down already, and was left as it was.
    /// </summary>
    AlreadyDown,

    Cut,
}

/// <summary>
///     Where a squad comes in: its anchor tile, a tile for each member, and the rift open there meanwhile.
/// </summary>
public sealed class KsRaidResponseSite
{
    [ViewVariables]
    public Vector2i Anchor;

    [ViewVariables]
    public List<Vector2i> Tiles = new();

    [ViewVariables]
    public EntityUid? RiftUid;
}

public sealed class KsRaidResponseSquad
{
    [ViewVariables]
    public List<EntityUid> Members = new();

    /// <summary>
    ///     At the centre, settled where it got stuck, or wiped out: no more orders.
    /// </summary>
    [ViewVariables]
    public bool Arrived;
}

/// <summary>
///     On a raid map whose rule has a <see cref="KsRaidResponseComponent"/>: how far its response has got. Raid maps are
///         never saved, so nothing here is data.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidResponseSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsRaidResponseStateComponent : Component
{
    [ViewVariables]
    public EntityUid RuleUid;

    [ViewVariables]
    public KsRaidResponsePhase Phase;

    /// <summary>
    ///     The trigger that set it off, by its index in the rule's list; -1 for an admin.
    /// </summary>
    [ViewVariables]
    public int TriggerIndex = -1;

    [ViewVariables, AutoPausedField]
    public TimeSpan OpenAt;

    [ViewVariables, AutoPausedField]
    public TimeSpan ArriveAt;

    /// <summary>
    ///     When polled triggers, or squads on their way, are next looked at.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan NextCheck;

    /// <summary>
    ///     When the squads stepped out.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan DeployedAt;

    /// <summary>
    ///     When squads on their way are next told the centre.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan NextOrder;

    /// <summary>
    ///     The tile the squads make for: the core's middle, or the middle of the facility's rooms; always reachable.
    /// </summary>
    [ViewVariables]
    public Vector2i Centre;

    /// <summary>
    ///     The zone of every tile of the facility, rooms, core and corridors.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, int> TileZone = new();

    /// <summary>
    ///     Who deployed into this raid and has not left it.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Contractors = new();

    /// <summary>
    ///     The deaths counted so far, by the index of the <see cref="KsRaidResponseGarrisonKilled"/> trigger counting them.
    /// </summary>
    [ViewVariables]
    public Dictionary<int, HashSet<EntityUid>> Killed = new();

    [ViewVariables]
    public KsRaidResponsePowerCut PowerCut;

    [ViewVariables]
    public List<KsRaidResponseSite> Sites = new();

    [ViewVariables]
    public List<KsRaidResponseSquad> Squads = new();
}
