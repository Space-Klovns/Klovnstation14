using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Content.Server._KS14.NPC.Dangers; // KS14
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Server.Power.EntitySystems; // KS14
using Content.Shared.Climbing.Components;
using Content.Shared.CombatMode;
using Content.Shared.DoAfter; // KS14
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using ClimbingComponent = Content.Shared.Climbing.Components.ClimbingComponent;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCSteeringSystem
{
    private void ApplySeek(Span<float> interest, Vector2 direction, float weight)
    {
        if (weight == 0f || direction == Vector2.Zero)
            return;

        var directionAngle = (float)direction.ToAngle().Theta;

        for (var i = 0; i < InterestDirections; i++)
        {
            var angle = i * InterestRadians;
            var dot = MathF.Cos(directionAngle - angle);
            dot = (dot + 1f) * 0.5f;
            interest[i] = Math.Clamp(interest[i] + dot * weight, 0f, 1f);
        }
    }

    #region Seek

    /// <summary>
    /// Takes into account agent-specific context that may allow it to bypass a node which is not FreeSpace.
    /// </summary>
    private bool IsFreeSpace(
        EntityUid uid,
        NPCSteeringComponent steering,
        PathPoly node)
    {
        // KS14 start: something loose on it that it pushes out of the way, whatever the navmesh said when the path was
        //      made - a closet shoved on ahead of it, down a corridor, onto a tile that was free. See
        //      NPCSteeringSystem.Klovn.Pushing.cs
        if (HasLooseBlocker(uid, steering, node))
            return false;
        // KS14 end

        if (node.Data.IsFreeSpace)
        {
            return true;
        }
        // Handle the case where the node is a climb, we can climb, and we are climbing.
        else if ((node.Data.Flags & PathfindingBreadcrumbFlag.Climb) != 0x0 &&
            (node.Data.Flags & PathfindingBreadcrumbFlag.Door) == 0x0 && /* KS14: added, a door over it may still be shut: looked up below */
            (steering.Flags & PathFlags.Climbing) != 0x0 &&
            TryComp<ClimbingComponent>(uid, out var climbing) &&
            climbing.IsClimbing)
        {
            return true;
        }

        // TODO: Ideally for "FreeSpace" we check all entities on the tile and build flags dynamically (pathfinder refactor in future).
        var ents = _entSetPool.Get();
        _lookup.GetLocalEntitiesIntersecting(node.GraphUid, node.Box.Enlarged(-0.04f), ents, flags: LookupFlags.Static);
        var result = true;

        if (ents.Count > 0)
        {
            var fixtures = _fixturesQuery.GetComponent(uid);
            var physics = _physicsQuery.GetComponent(uid);

            foreach (var intersecting in ents)
            {
                if (!_physics.IsCurrentlyHardCollidable((uid, fixtures, physics), intersecting))
                {
                    continue;
                }

                result = false;
                break;
            }
        }

        _entSetPool.Return(ents);
        return result;
    }

    /// <summary>
    /// Attempts to head to the target destination, either via the next pathfinding node or the final target.
    /// </summary>
    private bool TrySeek(
        EntityUid uid,
        InputMoverComponent mover,
        NPCSteeringComponent steering,
        PhysicsComponent body,
        TransformComponent xform,
        Angle offsetRot,
        float moveSpeed,
        Span<float> interest,
        float frameTime,
        ref bool forceSteer)
    {
        var ourCoordinates = xform.Coordinates;
        var destinationCoordinates = steering.Coordinates;
        var inLos = !steering.ForceMove;

        // Check if we're in LOS if that's required.
        // TODO: Need something uhh better not sure on the interaction between these.
        if (!steering.ForceMove && steering.ArriveOnLineOfSight)
        {
            // TODO: use vision range
            /* inLos = _interaction.InRangeUnobstructed(uid, steering.Coordinates, 10f); */
            inLos = KsHasLineToGoal(uid, steering, 10f); // KS14: or a clear shot

            if (inLos)
            {
                steering.LineOfSightTimer += frameTime;

                if (steering.LineOfSightTimer >= steering.LineOfSightTimeRequired)
                {
                    steering.Status = SteeringStatus.InRange;
                    ResetStuck(steering, ourCoordinates);
                    return true;
                }
            }
            else
            {
                steering.LineOfSightTimer = 0f;
            }
        }
        else
        {
            steering.LineOfSightTimer = 0f;
            steering.ForceMove = false;
        }

        // We've arrived, nothing else matters.
        if (_ksPlanetWrap.TryDistance(xform.Coordinates, destinationCoordinates, out var targetDistance) /* KS14: the short way round a wrapping planet */ &&
            inLos &&
            targetDistance <= steering.Range)
        {
            steering.Status = SteeringStatus.InRange;
            ResetStuck(steering, ourCoordinates);
            return true;
        }

        // KS14 start: this is as close as it goes. It stops dead, unlike arriving, where it goes on steering for the spot: with
        //      nothing to steer for, what is left of its last direction would carry it on through
        if (EndsInDanger(uid, steering, targetDistance))
        {
            steering.Status = SteeringStatus.InRange;
            ResetStuck(steering, ourCoordinates);
            return false;
        }
        // KS14 end

        // Grab the target position, either the next path node or our end goal..
        var targetCoordinates = GetTargetCoordinates(steering);
        var needsPath = false; // KS14: moved up from below

        // KS14 start: nodes a navmesh rebuild has invalidated are dropped, and a new path asked for, before giving up.
        //      This was below the NoPath check, so it never ran: a door opening rebuilds its chunk, and every NPC whose
        //      path went through it - one that had just forced it, say - gave up on the spot
        while (!targetCoordinates.IsValid(EntityManager) &&
            steering.CurrentPath.TryPeek(out var invalidPoly) &&
            !invalidPoly.IsValid())
        {
            steering.CurrentPath.Dequeue();
            // Try to get the next node temporarily.
            targetCoordinates = GetTargetCoordinates(steering);
            needsPath = true;
            ResetStuck(steering, ourCoordinates);
        }
        // KS14 end

        if (!targetCoordinates.IsValid(EntityManager))
        {
            steering.Status = SteeringStatus.NoPath;
            return false;
        }

        /* var needsPath = false; */ // KS14: moved up

        // KS14: unreachable here, below the NoPath check above; done before it instead
        /*
        // If the next node is invalid then get new ones
        if (!targetCoordinates.IsValid(EntityManager))
        {
            if (steering.CurrentPath.TryPeek(out var poly) &&
                (poly.Data.Flags & PathfindingBreadcrumbFlag.Invalid) != 0x0)
            {
                steering.CurrentPath.Dequeue();
                // Try to get the next node temporarily.
                targetCoordinates = GetTargetCoordinates(steering);
                needsPath = true;
                ResetStuck(steering, ourCoordinates);
            }
        }
        */

        // Check if mapids match.
        var targetMap = _transform.ToMapCoordinates(targetCoordinates);
        var ourMap = _transform.ToMapCoordinates(ourCoordinates);

        if (targetMap.MapId != ourMap.MapId)
        {
            steering.Status = SteeringStatus.NoPath;
            return false;
        }

        var direction = _ksPlanetWrap.Delta(ourMap, targetMap); // KS14: targetMap.Position - ourMap.Position; across a wrapping planet's seam if shorter

        // Need to be pretty close if it's just a node to make sure LOS for door bashes or the likes.
        bool arrived;

        // KS14: added the second half. With something shut or solid on that tile, a door say, it is dealt with below, as on
        //      any other: waiting to be in range of a spot in a shut doorway, it pressed against the door for good
        if (targetCoordinates.Equals(steering.Coordinates) &&
            (!steering.CurrentPath.TryPeek(out var lastNode) || IsFreeSpace(uid, steering, lastNode)))
        {
            // What's our tolerance for arrival.
            // If it's a pathfinding node it might be different to the destination.
            arrived = inLos /* KS14: added, or one waiting for a line to its target never counted as stuck */ && direction.Length() <= steering.Range;
        }
        // If next node is a free tile then get within its bounds.
        // This is to avoid popping it too early
        else if (steering.CurrentPath.TryPeek(out var node) && IsFreeSpace(uid, steering, node))
        {
            arrived = node.Box.Contains(ourCoordinates.Position) && !KsIsShortOfPathEnd(uid, steering, node, direction.Length(), targetDistance) /* KS14: added */;
        }
        // Try getting into blocked range I guess?
        // TODO: Consider melee range or the likes.
        else
        {
            arrived = direction.Length() <= SharedInteractionSystem.InteractionRange - 0.05f;
        }

        // Are we in range
        if (arrived)
        {
            // Node needs some kind of special handling like access or smashing.
            if (steering.CurrentPath.TryPeek(out var node) && !IsFreeSpace(uid, steering, node))
            {
                // Ignore stuck while handling obstacles.
                ResetStuck(steering, ourCoordinates);

                // Breaking behaviours and the likes.
                var status = TryHandleFlags(uid, steering, node);

                // TODO: Need to handle re-pathing in case the target moves around.
                switch (status)
                {
                    case SteeringObstacleStatus.Completed:
                        steering.DoAfterId = null;
                        break;
                    case SteeringObstacleStatus.Failed:
                        steering.DoAfterId = null;
                        // TODO: Blacklist the poly for next query
                        steering.Status = SteeringStatus.NoPath;
                        return false;
                    case SteeringObstacleStatus.Continuing:
                        CheckPath(uid, steering, xform, needsPath, targetDistance);
                        // KS14 start: stand still while forcing a door; prying stops if it moves. See NpcDoorSystem.
                        //      So does prying with its own claws, or climbing: their do-afters break on moving too,
                        //      and walking on into the door it is prying cancelled it, and steering gave up
                        if (_npcDoorSystem.IsBreaching(uid) || _doAfter.GetStatus(steering.DoAfterId) == DoAfterStatus.Running)
                            return false;
                        // KS14 end
                        return true;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }

            // Distance should already be handled above.
            // It was just a node, not the target, so grab the next destination (either the target or next node).
            if (steering.CurrentPath.Count > 0)
            {
                forceSteer = true;
                steering.CurrentPath.Dequeue();

                // Alright just adjust slightly and grab the next node so we don't stop moving for a tick.
                // TODO: If it's the last node just grab the target instead.
                targetCoordinates = GetTargetCoordinates(steering);

                if (!targetCoordinates.IsValid(EntityManager))
                {
                    SetDirection(uid, mover, steering, Vector2.Zero);
                    steering.Status = SteeringStatus.NoPath;
                    return false;
                }

                targetMap = _transform.ToMapCoordinates(targetCoordinates);

                // Can't make it again.
                if (ourMap.MapId != targetMap.MapId)
                {
                    SetDirection(uid, mover, steering, Vector2.Zero);
                    steering.Status = SteeringStatus.NoPath;
                    return false;
                }

                // Gonna resume now business as usual
                direction = _ksPlanetWrap.Delta(ourMap, targetMap); // KS14: targetMap.Position - ourMap.Position
                // KS14 start: a path that ends on the tile it began on gets it nowhere, and the check below never sees it, as it is
                //      done with each one the moment it has it
                if (KsHasLeftStuckTile(steering, ourCoordinates))
                {
                    ResetStuck(steering, ourCoordinates);
                }
                else if (KsIsStuckForGood(steering, moveSpeed))
                {
                    steering.Status = SteeringStatus.NoPath;
                    return false;
                }
                // KS14 end
            }
            else
            {
                needsPath = true;
            }
        }
        // Stuck detection
        // Check if we have moved further than the movespeed * stuck time.
        else if (AntiStuck &&
                 ourCoordinates.TryDistance(EntityManager, steering.LastStuckCoordinates, out var stuckDistance) &&
                 stuckDistance < NPCSteeringComponent.StuckDistance)
        {
            var stuckTime = _timing.CurTime - steering.LastStuckTime;
            // Either 1 second or how long it takes to move the stuck distance + buffer if we're REALLY slow.
            var maxStuckTime = Math.Max(1, NPCSteeringComponent.StuckDistance / moveSpeed * 1.2f);

            if (stuckTime.TotalSeconds > maxStuckTime)
            {
                // TODO: Blacklist nodes (pathfinder factor wehn)
                // TODO: This should be a warning but
                // A) NPCs get stuck on non-anchored static bodies still (e.g. closets)
                // KS14: closets are dynamic bodies, not static. The navmesh counts them, anchored or not, and blocks a
                //      tile one leaves too narrow to get through (PathfindingSystem.BlockNarrowGaps), so paths no longer
                //      run past them. Left: one reaching into the next tile, which only the tile its centre is on counts,
                //      or one pushed since its chunk was last rebuilt
                // B) NPCs still try to move in locked containers (e.g. cow, hamster)
                // and I don't want to spam grafana even harder than it gets spammed rn.
                Log.Debug($"NPC {ToPrettyString(uid)} found stuck at {ourCoordinates}");
                needsPath = true;

                if (stuckTime.TotalSeconds > maxStuckTime * 3)
                {
                    steering.Status = SteeringStatus.NoPath;
                    return false;
                }
            }
        }
        else
        {
            ResetStuck(steering, ourCoordinates);
        }

        // KS14: or going round and round its next node, which the check above takes for progress
        if (AntiStuck && steering.CurrentPath.Count > 0 && IsCirclingNode(steering, targetCoordinates, direction.Length(), moveSpeed))
        {
            Log.Debug($"NPC {ToPrettyString(uid)} found circling {targetCoordinates}");
            needsPath = true;
        }

        // If not in LOS and no path then get a new one fam.
        if ((!inLos && steering.ArriveOnLineOfSight && steering.CurrentPath.Count == 0) ||
            (!steering.ArriveOnLineOfSight && steering.CurrentPath.Count == 0))
        {
            needsPath = true;
        }

        // TODO: Probably need partial planning support i.e. patch from the last node to where the target moved to.
        CheckPath(uid, steering, xform, needsPath, targetDistance);

        // If we don't have a path yet then do nothing; this is to avoid stutter-stepping if it turns out there's no path
        // available but we assume there was.
        if (steering is { Pathfind: true, CurrentPath.Count: 0 })
            return true;

        if (moveSpeed == 0f || direction == Vector2.Zero)
        {
            steering.Status = SteeringStatus.NoPath;
            return false;
        }

        // KS14 start: keep out of portals it does not mean to use, by standing still if there is no way round
        direction = KsRoundDoorways((uid, steering), ourMap.Position, direction);
        if (direction == Vector2.Zero)
            return true;
        // KS14 end

        var input = direction.Normalized();
        input = KsCancelDrift(input, body.LinearVelocity, moveSpeed); // KS14: steer against sideways drift, not only at the target
        var tickMovement = moveSpeed * frameTime;

        // We have the input in world terms but need to convert it back to what movercontroller is doing.
        input = offsetRot.RotateVec(input);
        var norm = input.Normalized();
        var weight = MapValue(direction.Length(), tickMovement * 0.5f, tickMovement * 0.75f);

        ApplySeek(interest, norm, weight);

        // Prefer our current direction
        if (weight > 0f && body.LinearVelocity.LengthSquared() > 0f)
        {
            const float sameDirectionWeight = 0.1f;
            norm = body.LinearVelocity.Normalized();

            ApplySeek(interest, norm, sameDirectionWeight);
        }

        return true;
    }

    private void ResetStuck(NPCSteeringComponent component, EntityCoordinates ourCoordinates)
    {
        component.LastStuckCoordinates = ourCoordinates;
        component.LastStuckTime = _timing.CurTime;
    }

    private void CheckPath(EntityUid uid, NPCSteeringComponent steering, TransformComponent xform, bool needsPath, float targetDistance)
    {
        if (!_pathfinding)
        {
            steering.CurrentPath.Clear();
            steering.PathfindToken?.Cancel();
            steering.PathfindToken = null;
            return;
        }

        if (!needsPath && steering.CurrentPath.Count > 0)
        {
            needsPath = steering.CurrentPath.Count > 0 && (steering.CurrentPath.Peek().Data.Flags & PathfindingBreadcrumbFlag.Invalid) != 0x0;

            // If the target has sufficiently moved.
            var lastNode = steering.KsPlannedGoal ?? /* KS14: a planned path may end short of it on purpose; see KsSetPlannedPath */ GetCoordinates(steering.CurrentPath.Last());

            if (_ksPlanetWrap.TryDistance(lastNode, steering.Coordinates, out var lastDistance) /* KS14: lastNode.TryDistance(EntityManager, steering.Coordinates, out var lastDistance); a path that arrives within range across a wrapping planet's seam ends on the other side of it */ &&
                lastDistance > steering.RepathRange)
            {
                needsPath = true;
            }

            // KS14: a fire has started on the way since this path was found
            needsPath |= HasNewDanger(uid, steering);
        }

        // Request the new path.
        if (needsPath)
        {
            RequestPath(uid, steering, xform, targetDistance);
        }
    }

    // KS14 start
    /// <summary>
    /// The way to steer to get to a target in <paramref name="toTarget"/> (a unit vector) while moving at
    /// <paramref name="velocity"/>: towards it, and against whatever of the velocity is across that line. Steering only at
    /// the target turns the velocity slowly when the mob can only accelerate slowly, weightless above all: drifting
    /// sideways past a path node, shoved by a squadmate say, it goes round and round the node, never inside the tile it
    /// has to reach, and a new path starts with the same node. On its feet it accelerates ten times as fast, and this
    /// changes little but cutting corners a little tighter. Both are in world terms: the body's velocity is, as the mover
    /// turns its input by the grid's rotation before accelerating, so this goes before <c>input</c> is turned the other
    /// way. After it, on a turned grid, the whole velocity counted as drift, and the NPC steered against its own walking.
    /// </summary>
    private static Vector2 KsCancelDrift(Vector2 toTarget, Vector2 velocity, float moveSpeed)
    {
        if (moveSpeed <= 0f)
            return toTarget;

        var across = velocity - toTarget * Vector2.Dot(velocity, toTarget);
        var steer = toTarget * moveSpeed - across;

        return steer.LengthSquared() > 0f ? steer.Normalized() : toTarget;
    }

    /// <summary>
    /// How much nearer its node an NPC must get to count as getting nearer: less is jitter.
    /// </summary>
    private const float NodeProgressEpsilon = 0.05f;

    /// <summary>
    /// Whether <paramref name="steering"/> has got no nearer its next path node, <paramref name="node"/>, in as long as the
    /// stuck check allows, although it is moving. A free node is only reached from inside it, so one pushed off its line -
    /// by squadmates walking beside it, say - can come by it too fast to turn into it, and go round and round it at about
    /// a tile's distance. The stuck check goes by distance moved, so it never notices. A new path from where it is starts
    /// with a node it is already in.
    /// </summary>
    private bool IsCirclingNode(NPCSteeringComponent steering, EntityCoordinates node, float distance, float moveSpeed)
    {
        var now = _timing.CurTime;

        if (!node.Equals(steering.KsNode) || distance < steering.KsNodeClosest - NodeProgressEpsilon)
        {
            steering.KsNode = node;
            steering.KsNodeClosest = distance;
            steering.KsNodeClosestTime = now;
            return false;
        }

        // As long as the stuck check allows.
        var maxTime = Math.Max(1, NPCSteeringComponent.StuckDistance / moveSpeed * 1.2f);
        if ((now - steering.KsNodeClosestTime).TotalSeconds <= maxTime)
            return false;

        // Started over, so the path asked for has time to come before this asks again.
        steering.KsNodeClosest = distance;
        steering.KsNodeClosestTime = now;
        return true;
    }

    private static readonly TimeSpan DangerCheckInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// How far along its path to look for a danger: a few tiles' worth.
    /// </summary>
    private const int DangerCheckPolys = 12;

    /// <summary>
    /// How far ahead of a juke to look for a danger, in tiles. A tile: steering turns over a few ticks, not at once.
    /// </summary>
    private const float DangerStepReach = 1f;

    /// <summary>
    /// Whether <paramref name="uid"/> is stopped on a tile posing what it avoids. A path that has to cross a danger is
    /// not stopped on it: turned back from the far side of a fire every time, it would never get across. Only the dangers in
    /// <paramref name="only"/> count.
    /// </summary>
    public bool IsStandingInDanger(EntityUid uid, NpcTileDangerKind only = (NpcTileDangerKind) byte.MaxValue)
    {
        var dangers = _pathfindingSystem.GetAvoidedDangers(uid) & only;
        if (dangers == NpcTileDangerKind.None || !_pathfindingSystem.IsDangerous(Transform(uid).Coordinates, dangers))
            return false;

        return !IsFollowingPath(uid);
    }

    /// <summary>
    /// Whether <paramref name="uid"/> is on its way somewhere, along a path or waiting on one. Not so while juking, path
    /// or no path.
    /// </summary>
    public bool IsFollowingPath(EntityUid uid)
    {
        return TryComp<NPCSteeringComponent>(uid, out var steering) &&
            steering.Status == SteeringStatus.Moving &&
            steering.CanSeek &&
            (steering.CurrentPath.Count > 0 || steering.Pathfind);
    }

    /// <summary>
    /// Whether all that is left of the way is on tiles posing what <paramref name="uid"/> avoids, so that it should go no
    /// further. Crossing a danger gets it somewhere; ending on one, say a hostile standing in a fire, only leaves it there.
    /// </summary>
    private bool EndsInDanger(EntityUid uid, NPCSteeringComponent steering, float targetDistance)
    {
        var dangers = _pathfindingSystem.GetAvoidedDangers(uid);
        if (dangers == NpcTileDangerKind.None || !_pathfindingSystem.IsDangerous(steering.Coordinates, dangers))
            return false;

        // Close enough that no path is asked for, and it goes straight there.
        if (steering.CurrentPath.Count == 0)
            return targetDistance < steering.RepathRange;

        foreach (var poly in steering.CurrentPath)
        {
            if (!_pathfindingSystem.IsDangerous(poly, dangers))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Rules out the directions that would step onto a tile posing what <paramref name="uid"/> avoids. For a juke, which
    /// picks its own way, so that no path keeps it off one.
    /// </summary>
    private void AvoidDangerousSteps(EntityUid uid, NPCSteeringComponent steering, TransformComponent xform, Angle offsetRot, Span<float> danger)
    {
        var dangers = _pathfindingSystem.GetAvoidedDangers(uid);
        if (dangers == NpcTileDangerKind.None || xform.GridUid is not { } gridUid || xform.ParentUid != gridUid)
            return;

        // A step onto what it is standing in already is no worse than staying: inside a blast's reach every step is, and
        //      ruling them all out would hold it there.
        dangers &= ~_pathfindingSystem.GetDangersAt(xform.Coordinates).Posed;
        if (dangers == NpcTileDangerKind.None)
            return;

        var gridRotation = KsGetSteeringRotationOnGrid(gridUid, offsetRot);
        for (var i = 0; i < InterestDirections; i++)
        {
            var step = xform.LocalPosition + gridRotation.RotateVec(Directions[i]) * DangerStepReach;

            // At full strength now, not blended in over a few ticks: a juke writes its interest straight in, and would lead
            //      the danger by long enough to get there.
            if (_pathfindingSystem.IsDangerous(gridUid, step.Floored(), dangers))
                danger[i] = steering.Danger[i] = 1f;
        }
    }

    /// <summary>
    /// Notes where a path just found already passes what <paramref name="uid"/> avoids, for <see cref="HasNewDanger"/> to
    /// leave alone. Once a path, so a walk past a fire that burns all the while asks for one path, not one every check. Only
    /// if the dangers are what they were when it was asked for (<paramref name="dangerVersion"/>): one that started while
    /// it was being found is news, and finding it again is what <see cref="HasNewDanger"/> is for. Null for a path found
    /// without minding dangers at all, as a search that ran out of room going round them settles for: steering looks
    /// again as it gets nearer, where going round fits.
    /// </summary>
    private void NoteDangerOnPath(EntityUid uid, NPCSteeringComponent steering, int? dangerVersion)
    {
        steering.DangerOnPath.Clear();

        var dangers = _pathfindingSystem.GetAvoidedDangers(uid);
        if (dangers == NpcTileDangerKind.None || _pathfindingSystem.TileDangerVersion != dangerVersion)
            return;

        foreach (var poly in steering.CurrentPath)
        {
            if (_pathfindingSystem.IsNearDanger(poly, dangers))
                steering.DangerOnPath.Add(poly);
        }
    }

    /// <summary>
    /// Whether what <paramref name="uid"/> avoids has started up on or right beside the next stretch of its path since it was
    /// found. Not every tick, and only so far ahead, as the rest may have burnt out by then.
    /// </summary>
    private bool HasNewDanger(EntityUid uid, NPCSteeringComponent steering)
    {
        var now = _timing.CurTime;
        if (now < steering.NextDangerCheck)
            return false;

        steering.NextDangerCheck = now + DangerCheckInterval;

        var dangers = _pathfindingSystem.GetAvoidedDangers(uid);
        if (dangers == NpcTileDangerKind.None)
            return false;

        var checkedPolys = 0;
        foreach (var poly in steering.CurrentPath)
        {
            if (_pathfindingSystem.IsNearDanger(poly, dangers) && !steering.DangerOnPath.Contains(poly))
                return true;

            if (++checkedPolys >= DangerCheckPolys)
                break;
        }

        return false;
    }
    // KS14 end

    /// <summary>
    /// We may be pathfinding and moving at the same time in which case early nodes may be out of date.
    /// </summary>
    public void PrunePath(EntityUid uid, MapCoordinates mapCoordinates, Vector2 direction, List<PathPoly> nodes)
    {
        if (nodes.Count <= 1)
            return;

        // Work out if we're inside any nodes, then use the next one as the starting point.
        var index = 0;
        var found = false;

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var matrix = _transform.GetWorldMatrix(node.GraphUid);

            // Always want to prune the poly itself so we point to the next poly and don't backtrack.
            if (matrix.TransformBox(node.Box).Contains(mapCoordinates.Position))
            {
                index = i + 1;
                found = true;
                break;
            }
        }

        if (found)
        {
            nodes.RemoveRange(0, index);
            _pathfindingSystem.Simplify(nodes);
            return;
        }

        // Otherwise, take the node after the nearest node.

        // TODO: Really need layer support
        CollisionGroup mask = 0;

        if (TryComp<PhysicsComponent>(uid, out var physics))
        {
            mask = (CollisionGroup)physics.CollisionMask;
        }

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];

            if (!node.Data.IsFreeSpace)
                break;

            var nodeMap = _transform.ToMapCoordinates(node.Coordinates);

            // If any nodes are 'behind us' relative to the target we'll prune them.
            // This isn't perfect but should fix most cases of stutter stepping.
            if (nodeMap.MapId == mapCoordinates.MapId &&
                Vector2.Dot(direction, _ksPlanetWrap.Delta(mapCoordinates, nodeMap) /* KS14: nodeMap.Position - mapCoordinates.Position */) < 0f)
            {
                nodes.RemoveAt(i);
                continue;
            }

            break;
        }

        _pathfindingSystem.Simplify(nodes);
    }

    /// <summary>
    /// Get the coordinates we should be heading towards.
    /// </summary>
    private EntityCoordinates GetTargetCoordinates(NPCSteeringComponent steering)
    {
        // Depending on what's going on we may return the target or a pathfind node.

        // Even if we're at the last node may not be able to head to target in case we get stuck on a corner or the likes.
        if (_pathfinding && steering.CurrentPath.Count >= 1 && steering.CurrentPath.TryPeek(out var nextTarget))
        {
            return GetCoordinates(nextTarget);
        }

        return steering.Coordinates;
    }

    /// <summary>
    /// Gets the fraction this value is between min and max
    /// </summary>
    /// <returns></returns>
    private float MapValue(float value, float minValue, float maxValue)
    {
        if (maxValue > minValue)
        {
            var mapped = (value - minValue) / (maxValue - minValue);
            return Math.Clamp(mapped, 0f, 1f);
        }

        return value >= minValue ? 1f : 0f;
    }

    #endregion

    #region Static Avoidance

    /// <summary>
    /// Tries to avoid static blockers such as walls.
    /// KS14: and loose ones - closets, crates - as it looks up dynamic bodies too.
    /// </summary>
    private void CollisionAvoidance(
        EntityUid uid,
        NPCSteeringComponent steering,
        Angle offsetRot,
        Vector2 worldPos,
        float agentRadius,
        int layer,
        int mask,
        TransformComponent xform,
        Span<float> danger)
    {
        var objectRadius = 0.25f;
        var detectionRadius = MathF.Max(0.35f, agentRadius + objectRadius);
        var ents = _entSetPool.Get();
        _lookup.GetEntitiesInRange(uid, detectionRadius, ents, LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate);
        // Filter out stuff that we can pry/vault/bash through
        FilterObstacleEntities((uid, steering), mask, layer, ents, false);
        foreach (var ent in ents)
        {
            var xformB = _xformQuery.GetComponent(ent);

            if (!_physics.TryGetNearest(uid, ent,
                    out var pointA, out var pointB, out var distance,
                    xform, xformB))
            {
                continue;
            }

            if (distance > detectionRadius)
                continue;

            var weight = 1f;
            var obstacleDirection = pointB - pointA;

            // Inside each other so just use worldPos
            if (distance == 0f)
            {
                obstacleDirection = _transform.GetWorldPosition(xformB) - worldPos;
            }
            else
            {
                weight = (detectionRadius - distance) / detectionRadius;
            }

            if (obstacleDirection == Vector2.Zero)
                continue;

            obstacleDirection = offsetRot.RotateVec(obstacleDirection);
            var norm = obstacleDirection.Normalized();

            for (var i = 0; i < InterestDirections; i++)
            {
                var dot = Vector2.Dot(norm, Directions[i]);
                danger[i] = MathF.Max(dot * weight, danger[i]);
            }
        }

        _entSetPool.Return(ents);
    }

    /// <summary>
    ///     KS14: whether <paramref name="uid"/> stands on the tile <paramref name="poly"/> is part of. A poly never spans tiles.
    /// </summary>
    private bool KsIsOnPolyTile(EntityUid uid, PathPoly poly)
    {
        var transformComponent = _xformQuery.GetComponent(uid);
        if (transformComponent.ParentUid != poly.GraphUid)
            return false;

        var position = transformComponent.LocalPosition;
        var center = poly.Box.Center;
        return MathF.Floor(position.X) == MathF.Floor(center.X) && MathF.Floor(position.Y) == MathF.Floor(center.Y);
    }

    /// <summary>
    /// Filter down a list of entities into what can be considered obstacles.
    ///
    /// If allObstacles is set to false, don't filter out obstacles that can
    /// be avoided by prying/vaulting/punching.
    /// </summary>
    private void FilterObstacleEntities(
        Entity<NPCSteeringComponent> ent,
        int mask,
        int layer,
        HashSet<EntityUid> nearbyEntities,
        bool allObstacles = true)
    {
        if (!ent.Comp.CurrentPath.TryPeek(out var poly))
            return;

        var climbing = CompOrNull<ClimbingComponent>(ent.Owner);
        var combatMode = CompOrNull<CombatModeComponent>(ent.Owner);

        var checkDoors = (poly.Data.Flags & PathfindingBreadcrumbFlag.Door) != 0x0;
        var checkClimbs = (poly.Data.Flags & PathfindingBreadcrumbFlag.Climb) != 0x0 &&
                          (ent.Comp.Flags & PathFlags.Climbing) != 0x0 &&
                          climbing != null;
        var checkPush = (ent.Comp.Flags & PathFlags.Pushing) != 0x0; // KS14
        var checkSmash = (ent.Comp.Flags & PathFlags.Smashing) != 0x0 &&
                         combatMode != null &&
                         _melee.TryGetWeapon(ent, out _, out var weapon) &&
                         weapon.NextAttack <= _timing.CurTime;


        foreach (var nearbyEnt in nearbyEntities)
        {
            // Get rid of stuff we can phase through
            if (!_physicsQuery.TryGetComponent(nearbyEnt, out var otherBody) ||
                !otherBody.Hard ||
                !otherBody.CanCollide ||
                KsIsIgnoredController(nearbyEnt, otherBody) /* KS14: otherBody.BodyType == BodyType.KinematicController -> not a vehicle */ ||
                (mask & otherBody.CollisionLayer) == 0x0 &&
                (layer & otherBody.CollisionMask) == 0x0)
            {
                nearbyEntities.Remove(nearbyEnt);
                continue;
            }

            // If we just care about physical obstacles then this entity's checks are done.
            if (allObstacles)
                continue;

            // If we're walking into a door we can handle...
            if (checkDoors &&
                KsIsOnPolyTile(nearbyEnt, poly) && // KS14: that door, not every door nearby: a closed windoor beside the one
                                                   //      being gone through is as much in the way as a wall
                CanHandleDoor(ent, poly.Data.Flags, nearbyEnt))
                nearbyEntities.Remove(nearbyEnt);
            // Then check climbability
            else if (checkClimbs &&
                     CanHandleClimb((ent, climbing!), nearbyEnt, out _))
                nearbyEntities.Remove(nearbyEnt);
            // KS14 start: something loose it is going to push out of the way, on the tile it is pushing through
            else if (checkPush &&
                     otherBody.BodyType == BodyType.Dynamic &&
                     _xformQuery.GetComponent(nearbyEnt) is var nearbyTransform &&
                     nearbyTransform.ParentUid == poly.GraphUid &&
                     poly.Box.Enlarged(0.5f).Contains(nearbyTransform.LocalPosition))
                nearbyEntities.Remove(nearbyEnt);
            // KS14 end
            // Check if we can smash. Should also check if we can even damage the entity at some point.
            else if (checkSmash &&
                     _destructibleQuery.HasComponent(nearbyEnt) &&
                     !_vehicleQuery.HasComp(nearbyEnt) /* KS14: added, a hull is gone round, not smashed through */)
                nearbyEntities.Remove(nearbyEnt);
        }
    }

    private bool CanHandleDoor(Entity<NPCSteeringComponent> ent,
        PathfindingBreadcrumbFlag flags,
        EntityUid doorUid,
        bool allowPrying = true)
    {
        if (!_doorQuery.TryComp(doorUid, out var door))
            return false;

        if (door.State == DoorState.Opening)
            return true;

        var isAccessRequired = (flags & PathfindingBreadcrumbFlag.Access) != 0x0 &&
            _npcDoorSystem.RequiresAccess(doorUid) && !_npcDoorSystem.HasAdvertisedAccess(ent, doorUid); // KS14: !_accessReaderSystem.IsAllowed(ent, doorUid) -> what it believes, as NpcDoorSystem.GetDoorAccess
        var canInteract = (ent.Comp.Flags & PathFlags.Interact) != 0x0 &&
            this.IsPowered(doorUid, EntityManager); // KS14: ANK: check if it's powered first; otherwise, don't

        // If not access locked we're fine if it can be bumped open or we can interact
        if (!isAccessRequired
            && (door.BumpOpen || canInteract))
            return true;

        // Last possibility is that we can pry it open.
        return allowPrying && (ent.Comp.Flags & PathFlags.Prying) != 0x0;
    }

    private bool CanHandleClimb(
        Entity<ClimbingComponent> ent,
        EntityUid climbableUid,
        [NotNullWhen(true)] out ClimbableComponent? climbable)
    {
        if (!_climbableQuery.TryComp(climbableUid, out climbable))
            return false;

        // We're already climbing something, we're fine.
        if (ent.Comp.IsClimbing || ent.Comp.NextTransition != null)
            return true;

        // Actually check if we can climb this
        return _climb.CanVault(climbable, ent, climbableUid, out _);
    }

    #endregion

    #region Dynamic Avoidance

    /// <summary>
    /// Tries to avoid mobs of the same faction.
    /// </summary>
    private void Separation(
        EntityUid uid,
        Angle offsetRot,
        Vector2 worldPos,
        float agentRadius,
        int layer,
        int mask,
        PhysicsComponent body,
        TransformComponent xform,
        Span<float> danger)
    {
        var objectRadius = 0.25f;
        var detectionRadius = MathF.Max(0.35f, agentRadius + objectRadius);
        var ourVelocity = body.LinearVelocity;
        _factionQuery.TryGetComponent(uid, out var ourFaction);
        var ents = _entSetPool.Get();
        _lookup.GetEntitiesInRange(uid, detectionRadius, ents, LookupFlags.Dynamic | LookupFlags.Approximate);

        foreach (var ent in ents)
        {
            // TODO: If we can access the door or smth.
            if (!_physicsQuery.TryGetComponent(ent, out var otherBody) ||
                !otherBody.Hard ||
                !otherBody.CanCollide ||
                (mask & otherBody.CollisionLayer) == 0x0 &&
                (layer & otherBody.CollisionMask) == 0x0 ||
                !_factionQuery.TryGetComponent(ent, out var otherFaction) ||
                !_npcFaction.IsEntityFriendly((uid, ourFaction), (ent, otherFaction)) ||
                // Use <= 0 so we ignore stationary friends in case.
                Vector2.Dot(otherBody.LinearVelocity, ourVelocity) <= 0f)
            {
                continue;
            }

            var xformB = _xformQuery.GetComponent(ent);

            if (!_physics.TryGetNearest(uid, ent, out var pointA, out var pointB, out var distance, xform, xformB))
            {
                continue;
            }

            if (distance > detectionRadius)
                continue;

            var weight = 1f;
            var obstacleDirection = pointB - pointA;

            // Inside each other so just use worldPos
            if (distance == 0f)
            {
                obstacleDirection = _transform.GetWorldPosition(xformB) - worldPos;

                // Welp
                if (obstacleDirection == Vector2.Zero)
                {
                    obstacleDirection = _random.NextAngle().ToVec();
                }
            }
            else
            {
                weight = distance / detectionRadius;
            }

            obstacleDirection = offsetRot.RotateVec(obstacleDirection);
            var norm = obstacleDirection.Normalized();
            weight *= 0.25f;

            for (var i = 0; i < InterestDirections; i++)
            {
                var dot = Vector2.Dot(norm, Directions[i]);
                danger[i] = MathF.Max(dot * weight, danger[i]);
            }
        }

        _entSetPool.Return(ents);
    }

    #endregion

    // TODO: Alignment

    // TODO: Cohesion
    private void Blend(NPCSteeringComponent steering, float frameTime, Span<float> interest, Span<float> danger)
    {
        /*
         * Future sloth notes:
         * Pathfinder cleanup:
            - Cleanup whatever the fuck is happening in pathfinder
            - Use Flee for melee behavior / actions and get the seek direction from that rather than bulldozing
            - Must always have a path
            - Path should return the full version + the snipped version
            - Pathfinder needs to do diagonals
            - Next node is either <current node + 1> or <nearest node + 1> (on the full path)
            - If greater than <1.5m distance> repath
         */

        // IDK why I didn't do this sooner but blending is a lot better than lastdir for fixing stuttering.
        const float BlendWeight = 10f;
        var blendValue = Math.Min(1f, frameTime * BlendWeight);

        for (var i = 0; i < InterestDirections; i++)
        {
            var currentInterest = interest[i];
            var lastInterest = steering.Interest[i];
            var interestDiff = (currentInterest - lastInterest) * blendValue;
            steering.Interest[i] = lastInterest + interestDiff;

            var currentDanger = danger[i];
            var lastDanger = steering.Danger[i];
            var dangerDiff = (currentDanger - lastDanger) * blendValue;
            steering.Danger[i] = lastDanger + dangerDiff;
        }
    }
}
