// Trauma/KS14: moved DestructibleComponent to shared
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Shared.CombatMode;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems; // KS14
using Content.Server._KS14.NPC.Doors; // KS14
using Content.Shared.NPC;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Utility;
using ClimbableComponent = Content.Shared.Climbing.Components.ClimbableComponent;
using ClimbingComponent = Content.Shared.Climbing.Components.ClimbingComponent;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCSteeringSystem
{
    /*
     * For any custom path handlers, e.g. destroying walls, opening airlocks, etc.
     * Putting it onto steering seemed easier than trying to make a custom compound task for it.
     * I also considered task interrupts although the problem is handling stuff like pathfinding overlaps
     * Ideally we could do interrupts but that's TODO.
     */

    /*
     * TODO:
     * - Add path cap
     * - Circle cast BFS in LOS to determine targets.
     * - Store last known coordinates of X targets.
     * - Require line of sight for melee
     * - Add new behavior where they move to melee target's last known position (diffing theirs and current)
     *  then do the thing like from dishonored where it gets passed to a search system that opens random stuff.
     *
     * Also need to make sure it picks nearest obstacle path so it starts smashing in front of it.
     */

    [Dependency] private SharedDoorSystem _doorSystem = default!; // KS14
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!; // KS14
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<ClimbableComponent> _climbableQuery = default!;
    [Dependency] private EntityQuery<DestructibleComponent /* Trauma/KS14: moved DestructibleComponent to shared */> _destructibleQuery = default!;

    private SteeringObstacleStatus TryHandleFlags(EntityUid uid, NPCSteeringComponent component, PathPoly poly)
    {
        // KS14 start: loose things in the way, pushed out of it, before anything else here: the navmesh may not have
        //      known of them when the path was made. See NPCSteeringSystem.Klovn.Pushing.cs
        if (IsPushThrough(component, poly) || HasLooseBlocker(uid, component, poly))
            return TryPushObstacles(uid, component, poly);
        // KS14 end

        DebugTools.Assert(!poly.Data.IsFreeSpace);
        // TODO: Store PathFlags on the steering comp
        // and be able to re-check it.

        var layer = 0;
        var mask = 0;

        if (TryComp<FixturesComponent>(uid, out var manager))
        {
            (layer, mask) = _physics.GetHardCollision(uid, manager);
        }
        else
        {
            return SteeringObstacleStatus.Failed;
        }

        // TODO: Should cache the fact we're doing this somewhere.
        // See https://github.com/space-wizards/space-station-14/issues/11475
        if ((poly.Data.CollisionLayer & mask) != 0x0 ||
            (poly.Data.CollisionMask & layer) != 0x0)
        {
            var id = component.DoAfterId;

            // Still doing what we were doing before.
            var doAfterStatus = _doAfter.GetStatus(id);

            switch (doAfterStatus)
            {
                case DoAfterStatus.Running:
                    return SteeringObstacleStatus.Continuing;
                case DoAfterStatus.Cancelled:
                    return SteeringObstacleStatus.Failed;
            }

            var obstacleEnts = new List<EntityUid>();

            GetObstacleEntities(poly, mask, layer, obstacleEnts);
            var isDoor = (poly.Data.Flags & PathfindingBreadcrumbFlag.Door) != 0x0;
            var isAccessRequired = (poly.Data.Flags & PathfindingBreadcrumbFlag.Access) != 0x0;
            var isClimbable = (poly.Data.Flags & PathfindingBreadcrumbFlag.Climb) != 0x0 &&
                PathfindingSystem.CanClimbOnto(component.Flags, poly.Data.Flags); // KS14: not onto a glass table, unless it may

            // KS14 start: open any door we are allowed through, whether it opens by bumping or by clicking.
            //      Leaving bump-open doors to the NPC physically walking into them left NPCs standing in front of
            //      public airlocks, and it fell through to Failed below. TryOpen checks access, power and bolts.
            //      Upstream (and the old KS14 ANK version) split this on the Access flag instead:
            /*
            // Just walk into it stupid
            if (isDoor && !isAccessRequired)
            {
                // ... At least if it's not a bump open.
                foreach (var ent in obstacleEnts)
                {
                    if (!_doorQuery.TryGetComponent(ent, out var door))
                        continue;

                    if (!door.BumpOpen && (component.Flags & PathFlags.Interact) != 0x0)
                    {
                        if (door.State != DoorState.Opening)
                        {
                            _interaction.InteractionActivate(uid, ent);
                            return SteeringObstacleStatus.Continuing;
                        }
                    }
                }

                // If we get to here then didn't succeed for reasons.
            }
            */
            // A shut door here it could neither open nor force, if any: reported if nothing else gets it through.
            EntityUid? shutDoorUid = null;

            if (isDoor && (component.Flags & PathFlags.Interact) != 0x0)
            {
                // Doors on one tile are dealt with as a unit, whatever order they come in: forcing any of them is waited
                //      out, and a door giving way beside a shut one is no reason to wait on it.
                foreach (var breachedUid in obstacleEnts)
                {
                    if (_doorQuery.HasComponent(breachedUid) && _npcDoorSystem.IsBreaching(uid, breachedUid))
                        return SteeringObstacleStatus.Continuing;
                }

                var waitingOnDoor = false;

                foreach (var obstacleUid in obstacleEnts)
                {
                    if (!_doorQuery.TryGetComponent(obstacleUid, out var doorComponent))
                        continue;

                    // Shutters and blast doors open from their buttons, never by hand. Prying is all that is left.
                    var openByHand = doorComponent.ClickOpen || doorComponent.BumpOpen;

                    // Opening or open: the navmesh still shows it shut until its chunk is rebuilt. Closing or
                    //      denying: it will be closed, and openable again, in a moment. Either way, wait rather
                    //      than fall through to prying or smashing it.
                    if (doorComponent.State is DoorState.Opening or DoorState.Open ||
                        openByHand && doorComponent.State is DoorState.Closing or DoorState.Denying)
                    {
                        waitingOnDoor = true;
                        continue;
                    }

                    // A welded one is a shut one like any other: nothing below opens or pries it, and it is shut to it.
                    if (doorComponent.State is not (DoorState.Closed or DoorState.Welded))
                        continue;

                    if (openByHand)
                    {
                        // Asked before trying: trying may change what it would say.
                        var believedOpenable = _npcDoorSystem.GetDoorAccess(uid, obstacleUid) == NpcDoorAccess.Openable;

                        // Only tried if it thinks it opens for it, or it is the only way. A door it thinks is locked is
                        //      gone round like a locked one, so its access being added later does not let it through
                        //      without it ever having tried the door. Not by an NPC that pries or smashes its way
                        //      through: a locked door is no reason for it to go round.
                        var breaksThrough = (component.Flags & (PathFlags.Prying | PathFlags.Smashing)) != 0x0;
                        if (believedOpenable || breaksThrough || _npcDoorSystem.IsOnlyWay(uid, obstacleUid))
                        {
                            if (_doorSystem.TryOpen(obstacleUid, doorComponent, uid, quiet: true))
                                return SteeringObstacleStatus.Continuing;

                            // Thought it could get through, and could not: it was fooled. See NpcDoorSystem.
                            if (believedOpenable)
                                _npcDoorSystem.ReportRefused(uid, obstacleUid);
                        }
                        else if (_npcDoorSystem.TryDetourAroundDoor(uid, obstacleUid, component, believedLocked: true))
                        {
                            component.CurrentPath.Clear();
                            return SteeringObstacleStatus.Continuing;
                        }
                    }

                    // Shut to it, and the way it is going: go round it if there is a way round, and force it with
                    //      something it carries, if it does that, only when there is not. See NpcDoorSystem.
                    if (_npcDoorSystem.TryDetourAroundDoor(uid, obstacleUid, component))
                    {
                        component.CurrentPath.Clear();
                        return SteeringObstacleStatus.Continuing;
                    }

                    if (_npcDoorSystem.TryBreachBlockingDoor(uid, obstacleUid))
                        return SteeringObstacleStatus.Continuing;

                    // Part way through forcing it when something cut that short: it goes on in a moment.
                    if (_npcDoorSystem.IsWaitingToResumeBreach(uid, obstacleUid))
                        return SteeringObstacleStatus.Continuing;

                    shutDoorUid ??= obstacleUid;
                }

                // Every door here is giving way, or shut ones are being dealt with: wait.
                if (waitingOnDoor && shutDoorUid == null)
                    return SteeringObstacleStatus.Continuing;

                // Locked to us, bolted, unpowered or welded, with nothing to force it: fall through to prying or smashing.
            }
            // KS14 end

            if ((component.Flags & PathFlags.Prying) != 0x0 && isDoor &&
                (obstacleEnts.Count == 0 || KsTryPryDoor(uid, obstacleEnts, out id)) /* KS14: only if one of the doors here gives to it; else on to climbing what they stood over, or smashing */)
            {
                // KS14: in KsTryPryDoor, which does not take a refused pry for one under way
                /*
                // Get the relevant obstacle
                foreach (var ent in obstacleEnts)
                {
                    if (_doorQuery.TryGetComponent(ent, out var door) && door.State != DoorState.Open)
                    {
                        // TODO: Use the verb.

                        if (door.State != DoorState.Opening)
                            _pryingSystem.TryPry(ent, uid, out id, uid);

                        component.DoAfterId = id;
                        return SteeringObstacleStatus.Continuing;
                    }
                }
                */

                if (obstacleEnts.Count == 0)
                    return SteeringObstacleStatus.Completed;

                // KS14 start: in place of the above
                component.DoAfterId = id;
                return SteeringObstacleStatus.Continuing;
                // KS14 end
            }
            // Try climbing obstacles
            else if ((component.Flags & PathFlags.Climbing) != 0x0 && isClimbable &&
                !(isDoor && KsHasDoor(obstacleEnts)) /* KS14: not towards a door over it that is still shut */)
            {
                if (TryComp<ClimbingComponent>(uid, out var climbing))
                {
                    if (climbing.IsClimbing)
                    {
                        return SteeringObstacleStatus.Completed;
                    }
                    else if (climbing.NextTransition != null)
                    {
                        return SteeringObstacleStatus.Continuing;
                    }

                    // Get the relevant obstacle
                    foreach (var ent in obstacleEnts)
                    {
                        if (_climbableQuery.TryGetComponent(ent, out var table) &&
                            _climb.CanVault(table, uid, uid, out _) &&
                            _climb.TryClimb(uid, uid, ent, out id, table, climbing))
                        {
                            component.DoAfterId = id;
                            return SteeringObstacleStatus.Continuing;
                        }
                    }
                }

                if (obstacleEnts.Count == 0)
                    return SteeringObstacleStatus.Completed;
            }
            // Try smashing obstacles.
            else if ((component.Flags & PathFlags.Smashing) != 0x0)
            {
                // KS14 start: between blows, not out of them: giving up here had it hit a door once and then go round it
                if (_melee.TryGetWeapon(uid, out _, out var ksMeleeWeapon) && ksMeleeWeapon.NextAttack > _timing.CurTime && HasComp<CombatModeComponent>(uid))
                    return SteeringObstacleStatus.Continuing;
                // KS14 end

                if (_melee.TryGetWeapon(uid, out _, out var meleeWeapon) && meleeWeapon.NextAttack <= _timing.CurTime && TryComp<CombatModeComponent>(uid, out var combatMode))
                {
                    _combat.SetInCombatMode(uid, true, combatMode);
                    // TODO: This is a hack around grilles and windows.
                    _random.Shuffle(obstacleEnts);
                    var attackResult = false;

                    foreach (var ent in obstacleEnts)
                    {
                        // TODO: Validate we can damage it
                        if (_destructibleQuery.HasComponent(ent) &&
                            (shutDoorUid == null || shutDoorUid == ent) /* KS14: the door that stops it, not the counter under it */)
                        {
                            attackResult = KsTrySmash(uid, uid, meleeWeapon, ent); // KS14: _melee.AttemptLightAttack -> KsTrySmash, which fails if it does nothing
                            break;
                        }
                    }

                    _combat.SetInCombatMode(uid, false, combatMode);

                    // Blocked or the likes?
                    if (!attackResult)
                        return FailAtDoor(uid, shutDoorUid); // KS14: Failed -> FailAtDoor

                    if (obstacleEnts.Count == 0)
                        return SteeringObstacleStatus.Completed;

                    return SteeringObstacleStatus.Continuing;
                }
            }

            return FailAtDoor(uid, shutDoorUid); // KS14: Failed -> FailAtDoor
        }

        return SteeringObstacleStatus.Completed;
    }

    // KS14 start
    /// <summary>
    ///     Gives up on the way through, remembering the door that stopped it, if one did, so that its next path goes
    ///         round that door rather than back into it. See <see cref="NpcDoorSystem.ReportBlocked"/>.
    /// </summary>
    private SteeringObstacleStatus FailAtDoor(EntityUid uid, EntityUid? shutDoorUid)
    {
        if (shutDoorUid is { } doorUid)
            _npcDoorSystem.ReportBlocked(uid, doorUid);

        return SteeringObstacleStatus.Failed;
    }
    // KS14 end

    private void GetObstacleEntities(PathPoly poly, int mask, int layer, List<EntityUid> ents)
    {
        // TODO: Can probably re-use this from pathfinding or something
        if (!TryComp<MapGridComponent>(poly.GraphUid, out var grid))
        {
            return;
        }

        foreach (var ent in _mapSystem.GetLocalAnchoredEntities(poly.GraphUid, grid, poly.Box))
        {
            if (!_physicsQuery.TryGetComponent(ent, out var body) ||
                !body.Hard ||
                !body.CanCollide ||
                (body.CollisionMask & layer) == 0x0 && (body.CollisionLayer & mask) == 0x0)
            {
                continue;
            }

            ents.Add(ent);
        }
    }

    private enum SteeringObstacleStatus : byte
    {
        Completed,
        Failed,
        Continuing
    }
}
