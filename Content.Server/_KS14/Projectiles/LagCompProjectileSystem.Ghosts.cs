using System.Numerics;
using Content.Server.Movement.Components;
using Content.Shared.Eye;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Spawners;

namespace Content.Server._KS14.Projectiles;

public sealed partial class LagCompProjectileSystem
{
    private const string GhostFixtureId = "lag-compensation-ghost";

    // Generous upper bound on mob hitbox radii, padding the broadphase lookup so a target whose center sits
    // just past the max dodge distance isn't missed even though its hitbox still overlaps that point.
    public const float MaxHitboxRadius = 2.5f;

    // Safety net in case a ghost is somehow never resolved by a collision or projectile cleanup.
    private const float GhostLifetime = 7f;

    /// <summary>
    /// Re-rewinds a live ghost to stay <see cref="LagCompensationGhostComponent.LagDuration"/> behind its
    /// real target's recorded position, instead of leaving it frozen at its spawn-time snapshot. Keeps the
    /// ghost accurate across the projectile's whole flight, however long that takes.
    /// </summary>
    private void UpdateGhostPosition(Entity<LagCompensationGhostComponent> ghost, TransformComponent ghostTransformComponent, TimeSpan currentTime)
    {
        var targetUid = ghost.Comp.Target;

        if (TerminatingOrDeleted(targetUid) ||
            !_lagCompensationQuery.TryComp(targetUid, out var targetLagCompensationComponent) ||
            !_xformQuery.TryComp(targetUid, out var targetTransformComponent))
        {
            RemoveGhost(ghost.Comp.Projectile, ghost);
            return;
        }

        var rewoundTime = currentTime - ghost.Comp.LagDuration;
        var rewoundCoordinates = GetCompensatedCoordinates((targetUid, targetLagCompensationComponent, targetTransformComponent), rewoundTime);
        var rewoundMapCoordinates = _transform.ToMapCoordinates(rewoundCoordinates);

        // Target hopped maps since the ghost was spawned - leave the ghost where it last validly was rather
        // than snapping it across maps into whatever entity happens to occupy those coordinates there.
        if (rewoundMapCoordinates.MapId != ghostTransformComponent.MapID)
            return;

        _transform.SetCoordinates(ghost.Owner, ghostTransformComponent, rewoundCoordinates);
    }

    /// <summary>
    /// Spawns a rewound ghost for every <see cref="LagCompensationComponent"/> entity near the projectile's
    /// whole flight path - not just its muzzle point - that could plausibly have been dodging this shot, and
    /// registers each with the projectile so it's cleaned up once the shot resolves.
    /// </summary>
    private void SpawnCompensationGhosts(
        EntityUid projectileUid,
        EntityUid shooterUid,
        MapCoordinates projectileOrigin,
        Vector2 projectileDirection,
        float projectileSpeed,
        float maxDodgeDistance,
        TimeSpan lagDuration)
    {
        var searchBounds = GetFlightPathBounds(projectileOrigin.Position, projectileDirection, projectileSpeed, maxDodgeDistance);

        // Dynamic/Static cover every mob hitbox; Sundries (non-collidable bodies), Sensors (non-hard
        // fixtures), and Contained (recursing into container contents) are all irrelevant for a hard mob
        // hitbox and just add search cost. Approximate skips the tighter per-fixture polygon check in favour
        // of broadphase AABBs, which is fine here since every downstream check re-validates precisely anyway.
        const LookupFlags candidateFlags = LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate;

        var candidates = new HashSet<Entity<LagCompensationComponent>>();
        _lookup.GetEntitiesIntersecting(projectileOrigin.MapId, searchBounds, candidates, candidateFlags);

        var sentTime = _timing.CurTime - lagDuration;

        foreach (var candidate in candidates)
        {
            var targetUid = candidate.Owner;

            if (targetUid == shooterUid || targetUid == projectileUid)
                continue;

            if (!_xformQuery.TryComp(targetUid, out var targetTransformComponent) || targetTransformComponent.MapID != projectileOrigin.MapId)
                continue;

            if (!_fixturesQuery.TryComp(targetUid, out var targetFixturesComponent) ||
                FindHardFixture(targetFixturesComponent) is not { } targetFixture ||
                targetFixture.Shape is not PhysShapeCircle targetShape)
            {
                // Every mob hitbox in this game is a circle; skip anything unexpected rather than guess a shape.
                continue;
            }

            var rewoundCoordinates = GetCompensatedCoordinates((targetUid, candidate.Comp, targetTransformComponent), sentTime);
            var rewoundMapCoordinates = _transform.ToMapCoordinates(rewoundCoordinates);

            if (rewoundMapCoordinates.MapId != projectileOrigin.MapId)
                continue;

            SpawnGhost(projectileUid, targetUid, targetFixture, targetShape, rewoundCoordinates, lagDuration);
        }
    }

    /// <summary>
    /// Everywhere a target of a round fired from <paramref name="muzzlePosition"/> could be: along its whole flight, as
    /// far to either side as one could have dodged.
    /// </summary>
    private static Box2Rotated GetFlightPathBounds(Vector2 muzzlePosition, Vector2 projectileDirection, float projectileSpeed, float maxDodgeDistance)
    {
        // Ghosts never outlive GhostLifetime, so a candidate further down the trajectory than the projectile
        // could travel in that time isn't worth spawning one for - its ghost would time out before the
        // projectile could ever reach it.
        var maxTravelDistance = projectileSpeed * GhostLifetime;
        var halfWidth = maxDodgeDistance + MaxHitboxRadius;

        // A rectangle hugging the projectile's entire flight path rather than a circle around its muzzle -
        // a dodging target could plausibly be anywhere near the trajectory line, not only near where the gun
        // was fired from. Box2Rotated rotates its Box's corners *around* Origin, so the box itself has to be
        // built in world space starting at the muzzle, not at local (0,0) - otherwise the whole rectangle
        // rotates into empty space nowhere near the projectile. Straight down the trajectory (+X after
        // rotation) starts exactly at the muzzle, so nothing behind the shooter is ever included.
        var localBounds = new Box2(
            muzzlePosition.X,
            muzzlePosition.Y - halfWidth,
            muzzlePosition.X + maxTravelDistance,
            muzzlePosition.Y + halfWidth);
        return new Box2Rotated(localBounds, projectileDirection.ToAngle(), muzzlePosition);
    }

    /// <summary>
    /// Spawns an invisible physics proxy at <paramref name="coordinates"/> carrying a copy of
    /// <paramref name="targetShape"/>, and ties it to <paramref name="projectileUid"/>. Kept in sync with
    /// its real target every tick afterward by <see cref="UpdateGhostPosition"/> - this is just its initial
    /// position.
    /// </summary>
    private void SpawnGhost(EntityUid projectileUid, EntityUid targetUid, Fixture targetFixture, PhysShapeCircle targetShape, EntityCoordinates coordinates, TimeSpan lagDuration)
    {
        var ghostUid = Spawn(null, coordinates);

        var ghostTransformComponent = Transform(ghostUid);
        ghostTransformComponent.GridTraversal = false;

        // Never sent to anyone: a client has no use for it, there is one per mob near each round's path, moved every tick,
        //      and a modified client could read off them who is being compensated for whose lag.
        _visibilitySystem.AddLayer(ghostUid, (ushort)VisibilityFlags.KsServerOnly);

        var ghostPhysicsComponent = AddComp<PhysicsComponent>(ghostUid);
        var ghostFixturesComponent = EnsureComp<FixturesComponent>(ghostUid);

        // Not hard: a physical push-apart response is meaningless for a body that's deleted the instant it's
        // touched, and PredictedProjectileSystem's own OnStartCollide only processes hard fixtures - keeping
        // this soft means that generic handler leaves the ghost alone and OnGhostStartCollide is the only
        // thing that ever reacts to it.
        var ghostShape = new PhysShapeCircle(targetShape.Radius, targetShape.Position);
        _fixtures.TryCreateFixture(
            ghostUid,
            ghostShape,
            GhostFixtureId,
            hard: false,
            collisionLayer: targetFixture.CollisionLayer,
            collisionMask: targetFixture.CollisionMask,
            manager: ghostFixturesComponent,
            body: ghostPhysicsComponent);

        _physics.WakeBody(ghostUid, body: ghostPhysicsComponent);

        var ghostComponent = AddComp<LagCompensationGhostComponent>(ghostUid);
        ghostComponent.Projectile = projectileUid;
        ghostComponent.Target = targetUid;
        ghostComponent.LagDuration = lagDuration;

        var despawnComponent = EnsureComp<TimedDespawnComponent>(ghostUid);
        despawnComponent.Lifetime = GhostLifetime;

        var projectileComponent = EnsureComp<LagCompensatingProjectileComponent>(projectileUid);
        projectileComponent.Ghosts.Add(ghostUid);
        projectileComponent.IgnoredRealTargets.Add(targetUid);
    }

    /// <summary>
    /// The ghost is gone with its candidate unresolved (it despawned, or was deleted): the real target is hit as
    /// itself again, or the round would go through it. <see cref="RemoveGhost"/> and <see cref="CleanupGhosts"/>
    /// take the ghost off the projectile first, so there is nothing left to do for theirs.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGhostShutdown(Entity<LagCompensationGhostComponent> ghost, ref ComponentShutdown args)
    {
        if (TryComp<LagCompensatingProjectileComponent>(ghost.Comp.Projectile, out var projectileComponent) &&
            projectileComponent.Ghosts.Remove(ghost.Owner))
        {
            projectileComponent.IgnoredRealTargets.Remove(ghost.Comp.Target);
        }
    }

    private void RemoveGhost(EntityUid projectileUid, Entity<LagCompensationGhostComponent> ghost)
    {
        if (TryComp<LagCompensatingProjectileComponent>(projectileUid, out var projectileComponent))
        {
            projectileComponent.Ghosts.Remove(ghost.Owner);
            projectileComponent.IgnoredRealTargets.Remove(ghost.Comp.Target);
        }

        QueueDel(ghost.Owner);
    }

    private void CleanupGhosts(Entity<LagCompensatingProjectileComponent> projectile)
    {
        foreach (var ghostUid in projectile.Comp.Ghosts)
        {
            QueueDel(ghostUid);
        }

        projectile.Comp.Ghosts.Clear();
        projectile.Comp.IgnoredRealTargets.Clear();
    }
}
