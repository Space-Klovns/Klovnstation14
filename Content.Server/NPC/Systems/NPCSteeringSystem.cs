using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Components; // KS14
using Content.Server.Administration.Managers;
using Content.Server.Destructible;
using Content.Server.DoAfter;
using Content.Server.NPC.Components;
using Content.Server.NPC.Events;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Access.Systems;
using Content.Shared.CCVar;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.CombatMode;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.NPC.Events;
using Content.Shared.Physics;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared.Prying.Systems;
using Microsoft.Extensions.ObjectPool;
using Prometheus;
using Content.Shared.Destructible;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCSteeringSystem : SharedNPCSteeringSystem
{
    private static readonly Gauge ActiveSteeringGauge = Metrics.CreateGauge(
        "npc_steering_active_count",
        "Amount of NPCs trying to actively do steering");

    /*
     * We use context steering to determine which way to move.
     * This involves creating an array of possible directions and assigning a value for the desireability of each direction.
     *
     * There's multiple ways to implement this, e.g. you can average all directions, or you can choose the highest direction
     * , or you can remove the danger map entirely and only having an interest map (AKA game endeavour).
     * See http://www.gameaipro.com/GameAIPro2/GameAIPro2_Chapter18_Context_Steering_Behavior-Driven_Steering_at_the_Macro_Scale.pdf
     * (though in their case it was for an F1 game so used context steering across the width of the road).
     */

    [Dependency] private IAdminManager _admin = default!;
    [Dependency] private IConfigurationManager _configManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ClimbSystem _climb = default!;
    [Dependency] private DoAfterSystem _doAfter = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private NpcFactionSystem _npcFaction = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private PryingSystem _pryingSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private Content.Server._KS14.NPC.LineOfFire.NpcLineOfFireSystem _npcLineOfFireSystem = default!; // KS14
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private SharedMoverController _mover = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private Content.Shared._KS14.Planet.KsPlanetWrapSystem _ksPlanetWrap = default!; // KS14
    [Dependency] private SharedCombatModeSystem _combat = default!;
    /* [Dependency] private AccessReaderSystem _accessReaderSystem = default!; */ // KS14: ANK; removed again, steering goes by what the NPC believes about a door now, see NpcDoorSystem

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<MovementSpeedModifierComponent> _modifierQuery = default!;
    [Dependency] private EntityQuery<NpcFactionMemberComponent> _factionQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;

    private ObjectPool<HashSet<EntityUid>> _entSetPool =
        new DefaultObjectPool<HashSet<EntityUid>>(new SetPolicy<EntityUid>());

    /// <summary>
    /// Enabled antistuck detection so if an NPC is in the same spot for a while it will re-path.
    /// </summary>
    public bool AntiStuck = true;

    private bool _enabled;

    private bool _pathfinding = true;

    public static readonly Vector2[] Directions = new Vector2[InterestDirections];

    private readonly HashSet<ICommonSession> _subscribedSessions = new();

    private int _activeSteeringCount;

    public override void Initialize()
    {
        base.Initialize();

        _ksIsLoose = KsIsOutOfTheWay; // KS14: see KsIsBeelineClear
        _ksIsGoal = otherUid => otherUid == _ksBeelineGoalUid; // KS14: see KsHasLineToGoal
        Log.Level = LogLevel.Info;

        for (var i = 0; i < InterestDirections; i++)
        {
            Directions[i] = new Angle(InterestRadians * i).ToVec();
        }

        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        Subs.CVar(_configManager, CCVars.NPCEnabled, SetNPCEnabled, true);
        Subs.CVar(_configManager, CCVars.NPCPathfinding, SetNPCPathfinding, true);

        SubscribeLocalEvent<NPCSteeringComponent, ComponentShutdown>(OnSteeringShutdown);
        SubscribeNetworkEvent<RequestNPCSteeringDebugEvent>(OnDebugRequest);
    }

    private void SetNPCEnabled(bool obj)
    {
        if (!obj)
        {
            foreach (var (comp, mover) in EntityQuery<NPCSteeringComponent, InputMoverComponent>())
            {
                mover.CurTickSprintMovement = Vector2.Zero;
                comp.PathfindToken?.Cancel();
                comp.PathfindToken = null;
            }
        }

        _enabled = obj;
    }

    private void SetNPCPathfinding(bool value)
    {
        _pathfinding = value;

        if (!_pathfinding)
        {
            foreach (var comp in EntityQuery<NPCSteeringComponent>(true))
            {
                comp.PathfindToken?.Cancel();
                comp.PathfindToken = null;
            }
        }
    }

    private void OnDebugRequest(RequestNPCSteeringDebugEvent msg, EntitySessionEventArgs args)
    {
        if (!_admin.IsAdmin(args.SenderSession))
            return;

        if (msg.Enabled)
            _subscribedSessions.Add(args.SenderSession);
        else
            _subscribedSessions.Remove(args.SenderSession);
    }

    private void OnSteeringShutdown(EntityUid uid, NPCSteeringComponent component, ref ComponentShutdown args)
    {
        // Cancel any active pathfinding jobs as they're irrelevant.
        component.PathfindToken?.Cancel();
        component.PathfindToken = null;
    }

    /// <summary>
    /// Adds the AI to the steering system to move towards a specific target
    /// </summary>
    public NPCSteeringComponent Register(EntityUid uid, EntityCoordinates coordinates, NPCSteeringComponent? component = null)
    {
        if (Resolve(uid, ref component, false))
        {
            component.KsWalkLimit = null; // KS14: the last move's, even if this one is to the same spot

            if (component.Coordinates.Equals(coordinates))
                return component;

            component.PathfindToken?.Cancel();
            component.PathfindToken = null;
            component.CurrentPath.Clear();
        }
        else
        {
            component = AddComp<NPCSteeringComponent>(uid);
            component.Flags = _pathfindingSystem.GetFlags(uid);
        }

        ResetStuck(component, Transform(uid).Coordinates);
        component.Coordinates = coordinates;
        component.KsNode = EntityCoordinates.Invalid; // KS14: a new move, so no progress towards a node yet - see IsCirclingNode
        RemComp<NpcBackgroundMoveComponent>(uid); // KS14: a new move is the task at hand until its operator says otherwise
        return component;
    }

    /// <summary>
    /// Attempts to register the entity. Does nothing if the coordinates already registered.
    /// </summary>
    public bool TryRegister(EntityUid uid, EntityCoordinates coordinates, NPCSteeringComponent? component = null)
    {
        if (Resolve(uid, ref component, false) && component.Coordinates.Equals(coordinates))
        {
            return false;
        }

        Register(uid, coordinates, component);
        return true;
    }

    /// <summary>
    /// Stops the steering behavior for the AI and cleans up.
    /// </summary>
    public void Unregister(EntityUid uid, NPCSteeringComponent? component = null)
    {
        if (!Resolve(uid, ref component, false))
            return;

        if (TryComp(uid, out InputMoverComponent? controller))
        {
            controller.CurTickSprintMovement = Vector2.Zero;

            var ev = new SpriteMoveEvent(false);
            RaiseLocalEvent(uid, ref ev);
        }

        component.PathfindToken?.Cancel();
        component.PathfindToken = null;
        RemComp<NPCSteeringComponent>(uid);
        RemComp<NpcBackgroundMoveComponent>(uid); // KS14
        _ksNpcPassageSystem.Clear(uid); // KS14
        _npcDoorSystem.StopSteeringBreach(uid); // KS14: a door it was forcing on the way: the tool goes back now, not after whatever comes next has run with it in hand
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_enabled)
            return;

        // Not every mob has the modifier component so do it as a separate query.
        var npcs = new (EntityUid, NPCSteeringComponent, InputMoverComponent, TransformComponent)[Count<ActiveNPCComponent>()];

        var query = EntityQueryEnumerator<ActiveNPCComponent, NPCSteeringComponent, InputMoverComponent, TransformComponent>();
        var index = 0;

        while (query.MoveNext(out var uid, out _, out var steering, out var mover, out var xform))
        {
            npcs[index] = (uid, steering, mover, xform);
            index++;
        }

        // Dependency issues across threads.
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = 1,
        };
        var curTime = _timing.CurTime;

        _activeSteeringCount = 0;

        Parallel.For(0, index, options, i =>
        {
            var (uid, steering, mover, xform) = npcs[i];
            KsSteerByPassage/* KS14: Steer -> KsSteerByPassage, which is Steer unless its destination is on another map */(uid, steering, mover, xform, frameTime, curTime);
        });

        ActiveSteeringGauge.Set(_activeSteeringCount);

        if (_subscribedSessions.Count > 0)
        {
            var data = new List<NPCSteeringDebugData>(index);

            for (var i = 0; i < index; i++)
            {
                var (uid, steering, mover, _) = npcs[i];

                data.Add(new NPCSteeringDebugData(
                    GetNetEntity(uid),
                    mover.CurTickSprintMovement,
                    steering.Interest,
                    steering.Danger,
                    steering.DangerPoints));
            }

            var filter = Filter.Empty();
            filter.AddPlayers(_subscribedSessions);

            RaiseNetworkEvent(new NPCSteeringDebugEvent(data), filter);
        }
    }

    private void SetDirection(EntityUid uid, InputMoverComponent component, NPCSteeringComponent steering, Vector2 value, bool clear = true)
    {
        if (clear && value.Equals(Vector2.Zero))
        {
            steering.CurrentPath.Clear();
            Array.Clear(steering.Interest);
            Array.Clear(steering.Danger);
        }

        component.CurTickSprintMovement = value;
        component.LastInputTick = _timing.CurTick;
        component.LastInputSubTick = ushort.MaxValue;

        var ev = new SpriteMoveEvent(true);
        RaiseLocalEvent(uid, ref ev);
    }

    /// <summary>
    /// Go through each steerer and combine their vectors
    /// </summary>
    private void Steer(
        EntityUid uid,
        NPCSteeringComponent steering,
        InputMoverComponent mover,
        TransformComponent xform,
        float frameTime,
        TimeSpan curTime)
    {
        if (Deleted(steering.Coordinates.EntityId))
        {
            SetDirection(uid, mover, steering, Vector2.Zero);
            steering.Status = SteeringStatus.NoPath;
            return;
        }

        // No path set from pathfinding or the likes.
        if (steering.Status == SteeringStatus.NoPath)
        {
            SetDirection(uid, mover, steering, Vector2.Zero);
            return;
        }

        // KS14 start: part way over something it is climbing, it cannot move until it is over: that is waiting, not being
        //      stuck for good, which is what giving up the path below would make of it
        if (TryComp<ClimbingComponent>(uid, out var ksClimbingComponent) && ksClimbingComponent.NextTransition != null)
        {
            SetDirection(uid, mover, steering, Vector2.Zero);
            return;
        }
        // KS14 end

        // Can't move at all, just noop input.
        if (!mover.CanMove)
        {
            SetDirection(uid, mover, steering, Vector2.Zero);
            steering.Status = SteeringStatus.NoPath;
            return;
        }

        Interlocked.Increment(ref _activeSteeringCount);

        var agentRadius = steering.Radius;
        var worldPos = _transform.GetWorldPosition(xform);
        var (layer, mask) = _physics.GetHardCollision(uid);

        // Use rotation relative to parent to rotate our context vectors by.
        var offsetRot = -_mover.GetParentGridAngle(mover);
        _modifierQuery.TryGetComponent(uid, out var modifier);
        var moveSpeed = GetSprintSpeed(uid, modifier);
        var body = _physicsQuery.GetComponent(uid);
        var dangerPoints = steering.DangerPoints;
        dangerPoints.Clear();
        Span<float> interest = stackalloc float[InterestDirections];
        Span<float> danger = stackalloc float[InterestDirections];

        // TODO: This should be fly
        steering.CanSeek = true;

        var ev = new NPCSteeringEvent(steering, xform, worldPos, offsetRot);
        RaiseLocalEvent(uid, ref ev);
        // If seek has arrived at the target node for example then immediately re-steer.
        // Note: this seems like it's always true? Not sure when it should be false...
        var forceSteer = true;

        if (steering.CanSeek && !TrySeek(uid, mover, steering, body, xform, offsetRot, moveSpeed, interest, frameTime, ref forceSteer))
        {
            SetDirection(uid, mover, steering, Vector2.Zero);
            return;
        }

        DebugTools.Assert(!float.IsNaN(interest[0]));

        // Don't steer too frequently to avoid twitchiness.
        // This should also implicitly solve tie situations.
        // I think doing this after all the ops above is best?
        // Originally I had it way above but sometimes mobs would overshoot their tile targets.

        if (!forceSteer)
        {
            SetDirection(uid, mover, steering, steering.LastSteerDirection, false);
            return;
        }

        // Avoid static objects like walls
        CollisionAvoidance(uid, steering, offsetRot, worldPos, agentRadius, layer, mask, xform, danger);
        DebugTools.Assert(!float.IsNaN(danger[0]));

        Separation(uid, offsetRot, worldPos, agentRadius, layer, mask, body, xform, danger);

        // KS14 start: a juke takes no path
        if (!steering.CanSeek)
        {
            AvoidDangerousSteps(uid, steering, xform, offsetRot, danger);
            KsAvoidSteppingOffFloor(uid, steering, xform, offsetRot, danger);
        }
        // KS14 end

        // Blend last and current tick
        Blend(steering, frameTime, interest, danger);

        // Remove the danger map from the interest map.
        var desiredDirection = -1;
        var desiredValue = 0f;

        for (var i = 0; i < InterestDirections; i++)
        {
            var adjustedValue = Math.Clamp(steering.Interest[i] - steering.Danger[i], 0f, 1f);

            if (adjustedValue > desiredValue)
            {
                desiredDirection = i;
                desiredValue = adjustedValue;
            }
        }

        var resultDirection = Vector2.Zero;

        if (desiredDirection != -1)
        {
            resultDirection = new Angle(desiredDirection * InterestRadians).ToVec();
        }

        steering.LastSteerDirection = resultDirection;
        DebugTools.Assert(!float.IsNaN(resultDirection.X));
        SetDirection(uid, mover, steering, resultDirection, false);
    }

    private EntityCoordinates GetCoordinates(PathPoly poly)
    {
        if (!poly.IsValid())
            return EntityCoordinates.Invalid;

        return new EntityCoordinates(poly.GraphUid, poly.Box.Center);
    }

    // KS14 start
    /// <summary>
    /// How long a clear straight line to a near target is trusted before it is looked at again: a ray, and the path
    /// request is asked about every tick.
    /// </summary>
    private static readonly TimeSpan KsBeelineCheckInterval = TimeSpan.FromSeconds(0.3);

    /// <summary>
    /// Whether nothing anchored stands between <paramref name="uid"/> and its target, near enough to walk straight at
    /// (<see cref="NPCSteeringComponent.RepathRange"/>). Mobs don't count: they move, and the path would ignore them too.
    /// Nor does what the target coordinates are on: a goal that is itself anchored - a door, a machine - is not in its
    /// own way, and counted, every step of the last tile and a half to one asked for a path instead.
    /// </summary>
    private bool KsIsBeelineClear(EntityUid uid, NPCSteeringComponent steering, float targetDistance)
    {
        var now = _timing.CurTime;
        if (now < steering.KsBeelineClearUntil)
            return true;

        if (!KsIsStraightWalkClear(uid, steering.Coordinates, targetDistance))
            return false;

        steering.KsBeelineClearUntil = now + KsBeelineCheckInterval;
        return true;
    }

    /// <summary>
    /// <see cref="KsIsOutOfTheWay"/>, for <see cref="KsIsStraightWalkClear"/>. Made once, not per call.
    /// </summary>
    private SharedInteractionSystem.Ignored _ksIsLoose = default!;

    /// <summary>
    /// What the coordinates being checked by <see cref="KsIsStraightWalkClear"/> are on, for <see cref="_ksIsLoose"/>: set
    /// before each check, in place of a closure made for each. Steering runs one NPC at a time.
    /// </summary>
    private EntityUid _ksBeelineGoalUid;
    // KS14 end

    /// <summary>
    /// Get a new job from the pathfindingsystem
    /// </summary>
    private async void RequestPath(EntityUid uid, NPCSteeringComponent steering, TransformComponent xform, float targetDistance)
    {
        // If we already have a pathfinding request then don't grab another.
        // If we're in range then just beeline them; this can avoid stutter stepping and is an easy way to look nicer.
        // KS14: unless something is in the way - a railing, a table - when walking straight at it only presses it up
        //      against that, for good
        if (steering.Pathfind || targetDistance < steering.RepathRange && KsIsBeelineClear(uid, steering, targetDistance))
            return;

        // Short-circuit with no path.
        var targetPoly = _pathfindingSystem.GetPoly(steering.Coordinates);

        // If this still causes issues future sloth adjust the collision mask.
        // Thanks past sloth I already realised.
        if (targetPoly != null &&
            steering.Coordinates.Position.Equals(Vector2.Zero) &&
            !_pathfindingSystem.CrossesAvoidedDanger(uid, xform.Coordinates, steering.Coordinates) && // KS14: a straight line goes through whatever is in the way
            TryComp<PhysicsComponent>(uid, out var physics) &&
            _interaction.InRangeUnobstructed(uid, steering.Coordinates.EntityId, range: 30f, (CollisionGroup)physics.CollisionMask))
        {
            steering.CurrentPath.Clear();
            steering.CurrentPath.Enqueue(targetPoly);
            steering.KsPlannedGoal = null; // KS14
            return;
        }

        var ksToken = steering.PathfindToken = new CancellationTokenSource(); // KS14: ksToken
        var ksDestination = steering.Coordinates; // KS14: what this path is to, which is not its destination for good when it is going by ladder or portal; see KsSteerByPassage

        var flags = _pathfindingSystem.GetFlags(uid);
        var dangerVersion = _pathfindingSystem.TileDangerVersion; // KS14: see NoteDangerOnPath

        // KS14: on past being in range, when that is not all it takes to arrive
        /*
        var result = await _pathfindingSystem.GetPathSafe(
            uid,
            xform.Coordinates,
            steering.Coordinates,
            steering.Range,
            steering.PathfindToken.Token,
            flags);
        */
        var result = await KsGetPathOn(uid, steering, xform.Coordinates, ksDestination, targetDistance, flags, ksToken.Token); // KS14

        // KS14 start: a cancelled request still ends, as no path. It may have been sent elsewhere while the path was worked out,
        //      and this one is not to there; it may even be waiting for another by now
        if (steering.PathfindToken != ksToken)
            return;
        // KS14 end

        steering.PathfindToken = null;

        // KS14 start: or be deleted
        if (TerminatingOrDeleted(uid))
            return;
        // KS14 end

        if (result.Result == PathResult.NoPath)
        {
            steering.CurrentPath.Clear();

            // KS14 start: no way round the doors it was going round rather than forcing: they are the only way, so it
            //      asks again, through them. Not a failure
            if (_npcDoorSystem.GiveUpDetours(uid))
                return;
            // KS14 end

            steering.FailedPathCount++;

            if (steering.FailedPathCount >= NPCSteeringComponent.FailedPathLimit)
            {
                steering.Status = SteeringStatus.NoPath;
            }

            return;
        }

        var targetPos = _transform.ToMapCoordinates(ksDestination); // KS14: steering.Coordinates -> ksDestination
        var ourPos = _transform.GetMapCoordinates(uid, xform: xform);

        // KS14 start: going round doors it could force, a way round that needs another door forced, or is far longer,
        //      is no way round: it forces the door instead, asking again for a path through it. With no door to go back to,
        //      one longer than this move is worth is no way at all, and it is up to its plan to pick somewhere else
        if (!_npcDoorSystem.IsDetourWorthTaking(uid, ourPos, result.Path, targetPos) ||
            !KsTryTakeWithinLimit(steering, ourPos, result.Path, targetPos))
        {
            steering.CurrentPath.Clear();
            if (!_npcDoorSystem.GiveUpDetours(uid))
                steering.Status = SteeringStatus.NoPath;
            return;
        }
        // KS14 end

        PrunePath(uid, ourPos, _ksPlanetWrap.Delta(ourPos, targetPos) /* KS14: targetPos.Position - ourPos.Position */, result.Path);
        steering.CurrentPath = new Queue<PathPoly>(result.Path);
        steering.KsPlannedGoal = null; // KS14
        steering.KsNode = EntityCoordinates.Invalid; // KS14: a new path, so no progress towards a node yet - see IsCirclingNode
        NoteDangerOnPath(uid, steering, result.KsIgnoredDangers ? null : dangerVersion); // KS14
    }

    // TODO: Move these to movercontroller

    private float GetSprintSpeed(EntityUid uid, MovementSpeedModifierComponent? modifier = null)
    {
        if (!Resolve(uid, ref modifier, false))
        {
            return MovementSpeedModifierComponent.DefaultBaseSprintSpeed;
        }

        return modifier.CurrentSprintSpeed;
    }
}
