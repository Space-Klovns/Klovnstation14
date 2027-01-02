using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server._KS14.NPC.Dangers;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Actions;

/// <summary>
///     Dives towards <see cref="DestinationKey"/> with the world-targeted jump action <see cref="KsBaseActionOperator.Id"/>:
///         as far as <see cref="MaxDistance"/>, stopping short of the first thing the owner would crash into. Fails to plan
///         if the owner has no such action, it is on cooldown, or there is no dive of at least <see cref="MinDistance"/> -
///         a dive into a wall is not getting away - so make it optional.
/// </summary>
/// <remarks>
///     <para>
///         The jump goes all the way to its target, however far that is, which is why the target is worked out here and
///             is never the destination itself.
///     </para>
///     <para>
///         Never across a friend's line of fire (<see cref="NpcGunfireSystem.CrossesFire"/>): a dive is far too fast for
///             the shooter to allow for, so the diver does. Nor across anyone else's if there is a way round. Straight at
///             the destination if that is clear; otherwise turned off it by each of <see cref="SideTurns"/> in turn, to
///             whichever side lands nearer the destination. With no way clear of hostile fire, the same again minding
///             only friendly fire, unless all it would escape is a danger not worth being shot for (it stands in one, and
///             none of <see cref="WorthCrossingFire"/>). Asked when planning, and again as it goes: someone may have
///             opened fire since.
///     </para>
///     <para>
///         Nor does it land on a tile posing a danger the owner avoids, or where there is no floor; it may pass over either.
///             With no such landing, kinds of danger it is already standing in no longer count, or it could never dive within
///             a big blast; before that it would sooner cross hostile fire than stay in a fire or a blast. Ways are turned off as for
///             fire, and asked again as it goes: a grenade may have come to rest there since.
///     </para>
/// </remarks>
public sealed partial class DiveOperator : KsBaseActionOperator
{
    [Dependency] private NpcGunfireSystem _npcGunfireSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcSquadFireLaneSystem _npcSquadFireLaneSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [DataField] public string DestinationKey = "RetreatTargetCoordinates";

    /// <summary>
    ///     Where the dive lands, worked out while planning.
    /// </summary>
    [DataField] public string Key = "DiveCoordinates";

    [DataField] public float MaxDistance = 3.5f;

    [DataField] public float MinDistance = 1.5f;

    /// <summary>
    ///     How far short of an obstacle the dive stops.
    /// </summary>
    [DataField] public float ObstacleMargin = 0.6f;

    /// <summary>
    ///     How far off straight at the destination a dive may be turned, either way, to keep out of a line of fire: tried in
    ///         order. In degrees in YAML. Kept under a right angle, so a turned dive still gets it some way towards the
    ///         destination: at 60 degrees, half its length.
    /// </summary>
    [DataField] public List<Angle> SideTurns = new() { Angle.FromDegrees(30), Angle.FromDegrees(60) };

    /// <summary>
    ///     The kinds of danger worth crossing hostile fire to get out of, when there is no way clear of it.
    /// </summary>
    [DataField] public NpcTileDangerKind WorthCrossingFire = NpcTileDangerKind.Fire | NpcTileDangerKind.Blast;

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!TryGetValidAction(blackboard, out var ownerUid, out _) ||
            !blackboard.TryGetCoordinates(DestinationKey, EntityManager, out var destinationCoordinates) ||
            !TryGetDivePoint(ownerUid, destinationCoordinates, out var diveCoordinates))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { Key, diveCoordinates },
        });
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetCoordinates(Key, EntityManager, out var plannedCoordinates))
            return HTNOperatorStatus.Failed;

        // Someone has opened fire across it, or its end has become dangerous, since it was planned: another way, if there is one.
        var ownerUid = blackboard.GetOwner();
        var landingRules = GetLandingRules(ownerUid);
        var minimumClear = GetMinimumClear(ownerUid);
        var diveCoordinates = plannedCoordinates;
        if (!IsStillClear(ownerUid, plannedCoordinates, landingRules, minimumClear) &&
            !(blackboard.TryGetCoordinates(DestinationKey, EntityManager, out var destinationCoordinates) &&
              TryGetDivePoint(ownerUid, destinationCoordinates, out diveCoordinates)))
        {
            if (!IsStillClear(ownerUid, plannedCoordinates, IgnoreUnderfoot(ownerUid, landingRules), minimumClear))
                return HTNOperatorStatus.Failed;

            diveCoordinates = plannedCoordinates;
        }

        if (!TryDive(blackboard, ownerUid, diveCoordinates))
            return HTNOperatorStatus.Failed;

        return HTNOperatorStatus.Finished;
    }

    /// <summary>
    ///     Dives from a standstill: the jump adds to the speed the owner has, and at a run would take it well off the way
    ///         worked out for it.
    /// </summary>
    private bool TryDive(NPCBlackboard blackboard, EntityUid ownerUid, EntityCoordinates diveCoordinates)
    {
        if (!EntityManager.TryGetComponent<PhysicsComponent>(ownerUid, out var physicsComponent))
            return false;

        var runningVelocity = physicsComponent.LinearVelocity;
        _physicsSystem.SetLinearVelocity(ownerUid, Vector2.Zero, body: physicsComponent);

        var performed = TryPerformWorldAction(blackboard, diveCoordinates, throwOnWrongEvent: false);

        // It may do nothing: there is no jumping without gravity, or lying down.
        if (physicsComponent.LinearVelocity == Vector2.Zero)
            _physicsSystem.SetLinearVelocity(ownerUid, runningVelocity, body: physicsComponent);

        return performed;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<EntityCoordinates>(Key);
    }

    private bool TryGetDivePoint(EntityUid ownerUid, EntityCoordinates destinationCoordinates, out EntityCoordinates diveCoordinates)
    {
        diveCoordinates = default;

        var ownerMapCoordinates = _transformSystem.GetMapCoordinates(ownerUid);
        var destinationMapCoordinates = _transformSystem.ToMapCoordinates(destinationCoordinates);

        if (ownerMapCoordinates.MapId != destinationMapCoordinates.MapId)
            return false;

        var offset = destinationMapCoordinates.Position - ownerMapCoordinates.Position;
        var length = offset.Length();
        var distance = MathF.Min(length, MaxDistance);
        if (distance < MinDistance)
            return false;

        var straight = offset / length;

        // Turning off is for keeping out of fire and danger, not for getting round walls: with no room straight ahead, no dive.
        if (!TryGetLanding(ownerMapCoordinates, straight, distance, out _))
            return false;

        var landingRules = GetLandingRules(ownerUid);
        var search = new DiveSearch(ownerUid, ownerMapCoordinates, destinationMapCoordinates.Position, straight, distance, landingRules, GetMinimumClear(ownerUid));

        // Out of what it is standing in if it can be; failing that, no worse off.
        if (!TryFindDive(search, out var landing))
        {
            var looserRules = IgnoreUnderfoot(ownerUid, landingRules);
            if (looserRules == landingRules || !TryFindDive(search with { LandingRules = looserRules }, out landing))
                return false;
        }

        diveCoordinates = _transformSystem.ToCoordinates(landing);
        return true;
    }

    /// <summary>
    ///     A dive clear of all fire if it can be; failing that, of what it must be at least.
    /// </summary>
    private bool TryFindDive(in DiveSearch search, out MapCoordinates landing)
    {
        return TryFindDive(search, NpcFireSide.Any, out landing) ||
            search.MinimumClear != NpcFireSide.Any && TryFindDive(search, search.MinimumClear, out landing);
    }

    /// <summary>
    ///     A dive clear of <paramref name="avoided"/>'s fire, and safe to land: straight at the destination if that is, else
    ///         the least turn of <see cref="SideTurns"/> that is, to the side landing nearer the destination.
    /// </summary>
    private bool TryFindDive(in DiveSearch search, NpcFireSide avoided, out MapCoordinates landing)
    {
        if (TryDiveAlong(search, search.Straight, avoided, out landing))
            return true;

        foreach (var turn in SideTurns)
        {
            var leftClear = TryDiveAlong(search, turn.RotateVec(search.Straight), avoided, out var left);
            var rightClear = TryDiveAlong(search, (-turn).RotateVec(search.Straight), avoided, out var right);

            if (!leftClear && !rightClear)
                continue;

            landing = leftClear && (!rightClear ||
                (left.Position - search.Destination).LengthSquared() <= (right.Position - search.Destination).LengthSquared())
                ? left
                : right;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Where a dive along <paramref name="direction"/> lands, if it has room, is safe to land and is clear of
    ///         <paramref name="avoided"/>'s fire.
    /// </summary>
    private bool TryDiveAlong(in DiveSearch search, Vector2 direction, NpcFireSide avoided, out MapCoordinates landing)
    {
        return TryGetLanding(search.From, direction, search.Distance, out landing) &&
            IsSafeLanding(landing, search.LandingRules) &&
            !CrossesFire(search.OwnerUid, search.From, landing, avoided);
    }

    /// <summary>
    ///     Where a dive from <paramref name="from"/> along <paramref name="direction"/>, up to <paramref name="distance"/>,
    ///         lands: short of the first thing in the way, and at least <see cref="MinDistance"/> off.
    /// </summary>
    private bool TryGetLanding(MapCoordinates from, Vector2 direction, float distance, out MapCoordinates landing)
    {
        landing = default;

        var clearDistance = _npcLineOfSightSystem.GetClearDistance(from,
            direction,
            distance + ObstacleMargin,
            (int) CollisionGroup.MobMask);

        distance = MathF.Min(distance, clearDistance - ObstacleMargin);
        if (distance < MinDistance)
            return false;

        landing = from.Offset(direction * distance);
        return true;
    }

    /// <summary>
    ///     What <paramref name="ownerUid"/> will not land on right now: see <see cref="LandingRules"/>.
    /// </summary>
    private LandingRules GetLandingRules(EntityUid ownerUid)
    {
        return new LandingRules(_pathfindingSystem.GetAvoidedDangers(ownerUid),
            NeedsFloor: TryGetFloor(_transformSystem.GetMapCoordinates(ownerUid), out _, out _));
    }

    /// <summary>
    ///     <paramref name="rules"/> without the kinds of danger <paramref name="ownerUid"/> is standing in.
    /// </summary>
    private LandingRules IgnoreUnderfoot(EntityUid ownerUid, LandingRules rules)
    {
        return rules with { Dangers = rules.Dangers & ~GetDangersUnderfoot(ownerUid) };
    }

    private NpcTileDangerKind GetDangersUnderfoot(EntityUid ownerUid)
    {
        return TryGetFloor(_transformSystem.GetMapCoordinates(ownerUid), out var gridUid, out var tile)
            ? _pathfindingSystem.GetDangersAt(_mapSystem.ToCoordinates(gridUid, tile)).Posed
            : NpcTileDangerKind.None;
    }

    /// <summary>
    ///     Whose fire a dive must be clear of whatever happens: everyone's when all it gets <paramref name="ownerUid"/> out of
    ///         is a danger milder than being shot, else only its friends'.
    /// </summary>
    private NpcFireSide GetMinimumClear(EntityUid ownerUid)
    {
        var underfoot = GetDangersUnderfoot(ownerUid) & _pathfindingSystem.GetAvoidedDangers(ownerUid);
        return underfoot == NpcTileDangerKind.None || (underfoot & WorthCrossingFire) != 0
            ? NpcFireSide.Friendly
            : NpcFireSide.Any;
    }

    /// <summary>
    ///     Whether a dive already worked out is still clear of <paramref name="avoided"/>'s fire, and still safe to land.
    /// </summary>
    private bool IsStillClear(EntityUid ownerUid, EntityCoordinates diveCoordinates, LandingRules rules, NpcFireSide avoided)
    {
        var landing = _transformSystem.ToMapCoordinates(diveCoordinates);
        return IsSafeLanding(landing, rules) &&
            !CrossesFire(ownerUid, _transformSystem.GetMapCoordinates(ownerUid), landing, avoided);
    }

    private bool IsSafeLanding(MapCoordinates landing, LandingRules rules)
    {
        // With no floor there is no tile to pose a danger. The tiles of a hole do not, only the edge round it.
        return TryGetFloor(landing, out var gridUid, out var tile)
            ? !_pathfindingSystem.IsDangerous(gridUid, tile, rules.Dangers)
            : !rules.NeedsFloor;
    }

    /// <summary>
    ///     The floor tile at <paramref name="coordinates"/>, on whatever grid is there.
    /// </summary>
    private bool TryGetFloor(MapCoordinates coordinates, out EntityUid gridUid, out Vector2i tile)
    {
        tile = default;
        if (!_mapSystem.TryFindGridAt(coordinates, out gridUid, out var mapGridComponent))
            return false;

        var tileRef = _mapSystem.GetTileRef((gridUid, mapGridComponent), coordinates);
        tile = tileRef.GridIndices;
        return !tileRef.Tile.IsEmpty;
    }

    private bool CrossesFire(EntityUid ownerUid, MapCoordinates from, MapCoordinates to, NpcFireSide sides)
    {
        var clearance = _npcSquadFireLaneSystem.GetBodyRadius(ownerUid) + NpcGunfireSystem.DefaultFireMargin;
        return _npcGunfireSystem.CrossesFire(ownerUid, from, to, sides, clearance);
    }

    /// <summary>
    ///     What a landing is ruled out for: <paramref name="Dangers"/> its tile poses, and no floor, for a diver that has one
    ///         under it.
    /// </summary>
    private readonly record struct LandingRules(NpcTileDangerKind Dangers, bool NeedsFloor);

    /// <summary>
    ///     What stays the same for every way tried: <paramref name="Straight"/> is the way to the destination, and
    ///         <paramref name="Distance"/> as far as the dive may go. See <see cref="GetMinimumClear"/> for
    ///         <paramref name="MinimumClear"/>.
    /// </summary>
    private readonly record struct DiveSearch(
        EntityUid OwnerUid,
        MapCoordinates From,
        Vector2 Destination,
        Vector2 Straight,
        float Distance,
        LandingRules LandingRules,
        NpcFireSide MinimumClear);
}
