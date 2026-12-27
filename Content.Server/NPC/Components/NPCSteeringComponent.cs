using System.Numerics;
using System.Threading;
using Content.Server.NPC.Pathfinding;
using Content.Shared.DoAfter;
using Content.Shared.NPC;
using Robust.Shared.Map;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server.NPC.Components;

/// <summary>
/// Added to NPCs that are moving.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class NPCSteeringComponent : Component
{
    #region Context Steering

    /// <summary>
    /// Used to override seeking behavior for context steering.
    /// </summary>
    [ViewVariables]
    public bool CanSeek = true;

    /// <summary>
    /// Radius for collision avoidance.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public float Radius = 0.35f;

    [ViewVariables, DataField]
    public float[] Interest = new float[SharedNPCSteeringSystem.InterestDirections];

    [ViewVariables, DataField]
    public float[] Danger = new float[SharedNPCSteeringSystem.InterestDirections];

    // TODO: Update radius, also danger points debug only
    public readonly List<Vector2> DangerPoints = new();

    #endregion

    /// <summary>
    /// Set to true from other systems if you wish to force the NPC to move closer.
    /// </summary>
    [DataField("forceMove")]
    public bool ForceMove = false;

    [DataField("lastSteerDirection")]
    public Vector2 LastSteerDirection = Vector2.Zero;

    /// <summary>
    /// Last position we considered for being stuck.
    /// </summary>
    [DataField("lastStuckCoordinates")]
    public EntityCoordinates LastStuckCoordinates;

    [DataField("lastStuckTime", customTypeSerializer:typeof(TimeOffsetSerializer))]
    [AutoPausedField]
    public TimeSpan LastStuckTime;

    public const float StuckDistance = 1f;

    // KS14 start: progress towards the node it is making for, for an NPC going round and round it - see
    //      NPCSteeringSystem.IsCirclingNode
    /// <summary>
    /// The path node <see cref="KsNodeClosest"/> and <see cref="KsNodeClosestTime"/> are about.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates KsNode;

    /// <summary>
    /// The nearest it has got to <see cref="KsNode"/>.
    /// </summary>
    [ViewVariables]
    public float KsNodeClosest;

    /// <summary>
    /// When it last got nearer <see cref="KsNode"/> than ever before.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan KsNodeClosestTime;

    /// <summary>
    /// Until when the straight line to a target within <see cref="RepathRange"/> is known to be clear, so it may walk
    /// straight at it without a path. See NPCSteeringSystem.KsIsBeelineClear.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan KsBeelineClearUntil;

    /// <summary>
    /// Where the target was when <see cref="CurrentPath"/> was planned to somewhere short of it, to within shooting range
    /// say. The path is good until the target has moved from there. Without one, it is measured from the path's end.
    /// See NPCSteeringSystem.KsSetPlannedPath.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates? KsPlannedGoal;

    /// <summary>
    /// How much further than planned this move may take it, if there is a limit. Any other way that is longer is no way,
    /// and the move fails. See NPCSteeringSystem.KsSetPlannedPath.
    /// </summary>
    [ViewVariables]
    public Content.Server._KS14.NPC.Pathfinding.KsWalkLimit? KsWalkLimit;
    // KS14 end

    /// <summary>
    /// Have we currently requested a path.
    /// </summary>
    [ViewVariables]
    public bool Pathfind => PathfindToken != null;

    /// <summary>
    /// Are we considered arrived if we have line of sight of the target.
    /// </summary>
    [DataField("arriveOnLineOfSight")]
    public bool ArriveOnLineOfSight = false;

    /// <summary>
    /// KS14: for <see cref="ArriveOnLineOfSight"/>, whether what counts is having a clear shot rather than a clear way.
    /// </summary>
    [ViewVariables]
    public bool KsArriveOnLineOfFire;

    /// <summary>
    /// How long the target has been in line of sight if applicable.
    /// </summary>
    [DataField("lineOfSightTimer")]
    public float LineOfSightTimer = 0f;

    [DataField("lineOfSightTimeRequired")]
    public float LineOfSightTimeRequired = 0.5f;

    [ViewVariables] public CancellationTokenSource? PathfindToken = null;

    /// <summary>
    /// Current path we're following to our coordinates.
    /// </summary>
    [ViewVariables] public Queue<PathPoly> CurrentPath = new();

    /// <summary>
    /// End target that we're trying to move to.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)] public EntityCoordinates Coordinates;

    /// <summary>
    /// How close are we trying to get to the coordinates before being considered in range.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)] public float Range = 0.2f;

    /// <summary>
    /// How far does the last node in the path need to be before considering re-pathfinding.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)] public float RepathRange = 1.5f;

    // KS14 start
    /// <summary>
    /// When to next look along the path for a danger that has started up on it since it was found.
    /// </summary>
    [ViewVariables, AutoPausedField] public TimeSpan NextDangerCheck;

    /// <summary>
    /// The nodes of the current path that were already on or beside a danger when it was found: the way round was dearer,
    /// or there was none. Finding those again is no reason to look for another path.
    /// </summary>
    [ViewVariables] public readonly HashSet<PathPoly> DangerOnPath = new();
    // KS14 end

    public const int FailedPathLimit = 3;

    /// <summary>
    /// How many times we've failed to pathfind. Once this hits the limit we'll stop steering.
    /// </summary>
    [ViewVariables] public int FailedPathCount;

    [ViewVariables] public SteeringStatus Status = SteeringStatus.Moving;

    [ViewVariables(VVAccess.ReadWrite)] public PathFlags Flags = PathFlags.None;

    /// <summary>
    /// If the NPC is using a do_after to clear an obstacle.
    /// </summary>
    [DataField("doAfterId")]
    public DoAfterId? DoAfterId = null;
}

public enum SteeringStatus : byte
{
    /// <summary>
    /// If we can't reach the target (e.g. different map).
    /// </summary>
    NoPath,

    /// <summary>
    /// Are we moving towards our target
    /// </summary>
    Moving,

    /// <summary>
    /// Are we currently in range of our target.
    /// </summary>
    InRange,
}
