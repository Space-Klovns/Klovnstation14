// KS14: added in this fork
using System.Numerics;
using Content.Server._KS14.NPC.Passages;
using Content.Server.NPC.Components;
using Content.Shared._KS14.Portal;
using Content.Shared.Movement.Components;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Getting to a destination on another map, by a passage: a ladder, a portal. See <see cref="KsNpcPassageSystem"/>.
/// </summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private KsNpcPassageSystem _ksNpcPassageSystem = default!;
    [Dependency] private KsPortalTravelSystem _ksPortalTravelSystem = default!;

    /// <summary>
    ///     <see cref="Steer"/>, but for a destination on another map it steers for the passage that leads towards
    ///         that map, and takes it on getting there. Without one that does, it is <see cref="Steer"/>, which has no
    ///         path to another map.
    /// </summary>
    private void KsSteerByPassage(
        EntityUid uid,
        NPCSteeringComponent steering,
        InputMoverComponent mover,
        TransformComponent xform,
        float frameTime,
        TimeSpan curTime)
    {
        // A destination on its own map, as nearly all are.
        if (!TryComp(steering.Coordinates.EntityId, out TransformComponent? destinationTransform) ||
            destinationTransform.MapUid is not { } destinationMapUid ||
            destinationMapUid == xform.MapUid)
        {
            // Just come through the last passage: what is left of its path is on the map it left.
            if (_ksNpcPassageSystem.Clear(uid))
                KsDropPath(steering);

            Steer(uid, steering, mover, xform, frameTime, curTime);
            return;
        }

        if (!_ksNpcPassageSystem.TryGetPassage(uid, xform, destinationMapUid, out var passage, out var isNewPassage))
        {
            Steer(uid, steering, mover, xform, frameTime, curTime);
            return;
        }

        // Part way through taking it, a ladder that takes time to climb, say: it stands still for it.
        if (_ksNpcPassageSystem.IsWaiting(uid))
        {
            SetDirection(uid, mover, steering, Vector2.Zero, clear: false);
            return;
        }

        // Whatever path it has is to somewhere else.
        if (isNewPassage)
            KsDropPath(steering);

        // The passage is its destination for as long as this call and no longer: all of Steer goes by the
        //      destination, and whatever reads it between calls, its operator for one, gets the real one.
        var destination = steering.Coordinates;
        var range = steering.Range;
        var arriveOnLineOfSight = steering.ArriveOnLineOfSight;
        var arriveOnLineOfFire = steering.KsArriveOnLineOfFire;

        steering.Coordinates = Transform(passage).Coordinates;
        steering.Range = passage.Comp.Range;
        steering.ArriveOnLineOfSight = false;
        steering.KsArriveOnLineOfFire = false;

        Steer(uid, steering, mover, xform, frameTime, curTime);

        steering.Coordinates = destination;
        steering.Range = range;
        steering.ArriveOnLineOfSight = arriveOnLineOfSight;
        steering.KsArriveOnLineOfFire = arriveOnLineOfFire;

        if (steering.Status != SteeringStatus.InRange)
            return;

        // At the passage, which is not at its destination: it is still on its way.
        steering.Status = SteeringStatus.Moving;

        if (_ksNpcPassageSystem.Take(uid, passage))
        {
            KsDropPath(steering);
            return;
        }

        // Nothing took it up, so it is one that is walked into, and it is on the middle of it untaken: it walks on as
        //      it was going, out the other side, which is what crossing a portal's doorway is.
        SetDirection(uid, mover, steering, steering.LastSteerDirection, clear: false);
    }

    /// <summary>
    ///     <paramref name="direction"/>, or the way round if a portal's doorway to another map, other than the one it is making for,
    ///         is in it. The navmesh takes a doorway for open floor. An NPC come out of one on the side away from where it is going
    ///         would walk back into it, over and over.
    /// </summary>
    private Vector2 KsRoundDoorways(Entity<NPCSteeringComponent> entity, Vector2 worldPosition, Vector2 direction)
    {
        var passageUid = _ksNpcPassageSystem.GetPassage(entity);
        if (!_ksPortalTravelSystem.TryGetWayRound(entity, worldPosition + direction, passageUid, out var wayRound, out var isGoalOnLine))
            return direction;

        if (!isGoalOnLine)
            return wayRound - worldPosition;

        // On the doorway's own line, which the middles of tiles often are. It goes round if its path comes off the line on
        //      the other side, however far along: the row may be longer than what is near enough to be known of.
        foreach (var poly in entity.Comp.CurrentPath)
        {
            if (!Exists(poly.GraphUid))
                break;

            var laterGoal = _transform.ToMapCoordinates(poly.Coordinates).Position;
            if (_ksPortalTravelSystem.TryGetWayRound(entity, laterGoal, passageUid, out var laterWayRound, out isGoalOnLine) && !isGoalOnLine)
                return laterWayRound - worldPosition;
        }

        return wayRound - worldPosition;
    }

    private static void KsDropPath(NPCSteeringComponent steering)
    {
        steering.PathfindToken?.Cancel();
        steering.PathfindToken = null;
        steering.CurrentPath.Clear();
    }
}
