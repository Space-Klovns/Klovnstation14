using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Whether a straight walk somewhere is a walk at all, for steering's beeline and for anything that would send an NPC
///         straight at something.
/// </summary>
public sealed partial class NPCSteeringSystem
{
    /// <summary>
    ///     Whether <paramref name="uid"/> could walk in a straight line to <paramref name="coordinates"/>, up to
    ///         <paramref name="distance"/> away: nothing anchored it collides with stands in between (glass, a railing, a
    ///         table, a field), nor a parked vehicle or other body over several tiles, and it crosses no danger it would
    ///         never walk into. Mobs don't count: they move. Nor does
    ///         whatever the coordinates are on: a goal anchored itself - a door, a machine - is not in its own way, and
    ///         neither is what it rides, or what <paramref name="uid"/> does. Nor is <paramref name="targetUid"/>, what is
    ///         walked to, when the coordinates are not on it: a parked vehicle walked to is not in its own way.
    /// </summary>
    /// <remarks>
    ///     Sight says nothing about this: a hostile seen through a window is no nearer for it.
    /// </remarks>
    public bool KsIsStraightWalkClear(EntityUid uid,
        EntityCoordinates coordinates,
        float distance,
        EntityUid? targetUid = null)
    {
        _ksBeelineGoalUid = coordinates.EntityId;
        _ksBeelineTargetUid = targetUid;
        _ksBeelineWalkerUid = uid;

        if (!TryComp<PhysicsComponent>(uid, out var physicsComponent) ||
            !_interaction.InRangeUnobstructed(uid,
                coordinates,
                distance + 0.1f,
                (CollisionGroup) physicsComponent.CollisionMask,
                _ksIsLoose))
            return false;

        // Nor an armed tesla gate, which no ray sees: it is no wall, only certain death.
        return !_pathfindingSystem.CrossesAvoidedDanger(uid, Transform(uid).Coordinates, coordinates, onlyImpassable: true);
    }

    /// <summary>
    ///     Who walks to <see cref="_ksBeelineGoalUid"/>. Only meaningful during the check, like that one.
    /// </summary>
    private EntityUid _ksBeelineWalkerUid;

    /// <summary>
    ///     What is walked to, if the check was told. Only meaningful during the check.
    /// </summary>
    private EntityUid? _ksBeelineTargetUid;

    /// <summary>
    ///     Whether a straight walk may ignore <paramref name="otherUid"/>: the goal, what the goal or the walker rides, and
    ///         anything loose, unless the navmesh counts it on several tiles
    ///         (<see cref="Pathfinding.PathfindingSystem.KsBlocksOtherTiles"/>), as it does a parked vehicle.
    /// </summary>
    private bool KsIsOutOfTheWay(EntityUid otherUid)
    {
        if (otherUid == _ksBeelineGoalUid || otherUid == _ksBeelineTargetUid)
            return true;

        if (Transform(otherUid).Anchored)
            return false;

        return !_pathfindingSystem.KsBlocksOtherTiles(otherUid) ||
            KsRides(_ksBeelineGoalUid, otherUid) ||
            KsRides(_ksBeelineWalkerUid, otherUid);
    }

    /// <summary>
    ///     Whether <paramref name="riderUid"/> is on or in <paramref name="carrierUid"/>, however deep.
    /// </summary>
    private bool KsRides(EntityUid riderUid, EntityUid carrierUid)
    {
        for (var parentUid = Transform(riderUid).ParentUid; parentUid.IsValid(); parentUid = Transform(parentUid).ParentUid)
        {
            if (parentUid == carrierUid)
                return true;
        }

        return false;
    }
}
