using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.Events;
using Content.Server.Weapons.Melee;
using Content.Shared.NPC;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCJukeSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MeleeWeaponSystem _melee = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private Content.Shared._KS14.Planet.KsPlanetWrapSystem _ksPlanetWrap = default!; // KS14

    [Dependency] private EntityQuery<NPCMeleeCombatComponent> _npcMeleeQuery = default!;
    [Dependency] private EntityQuery<NPCRangedCombatComponent> _npcRangedQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NPCJukeComponent, NPCSteeringEvent>(OnJukeSteering);
    }

    private void OnJukeSteering(EntityUid uid, NPCJukeComponent component, ref NPCSteeringEvent args)
    {
        if (component.JukeType == JukeType.AdjacentTile)
        {
            if (_npcRangedQuery.TryGetComponent(uid, out var ranged) &&
                ranged.Status == CombatStatus.NotInSight)
            {
                component.TargetTile = null;
                return;
            }

            if (_timing.CurTime < component.NextJuke)
            {
                component.TargetTile = null;
                return;
            }

            if (!TryComp<MapGridComponent>(args.Transform.GridUid, out var grid))
            {
                component.TargetTile = null;
                return;
            }

            var currentTile = _mapSystem.CoordinatesToTile(args.Transform.GridUid.Value, grid, args.Transform.Coordinates);

            if (component.TargetTile == null)
            {
                var targetTile = currentTile;
                var startIndex = _random.Next(8);
                _physicsQuery.TryGetComponent(uid, out var ownerPhysics);
                var collisionLayer = ownerPhysics?.CollisionLayer ?? 0;
                var collisionMask = ownerPhysics?.CollisionMask ?? 0;

                for (var i = 0; i < 8; i++)
                {
                    var index = (startIndex + i) % 8;
                    var neighbor = ((Direction)index).ToIntVec() + currentTile;
                    var valid = true;

                    // TODO: Probably make this a helper on engine maybe
                    var tileBounds = new Box2(neighbor, neighbor + grid.TileSize);
                    tileBounds = tileBounds.Enlarged(-0.1f);

                    foreach (var ent in _lookup.GetEntitiesIntersecting(args.Transform.GridUid.Value, tileBounds))
                    {
                        if (ent == uid ||
                            !_physicsQuery.TryGetComponent(ent, out var physics) ||
                            !physics.CanCollide ||
                            !physics.Hard ||
                            ((physics.CollisionMask & collisionLayer) == 0x0 &&
                            (physics.CollisionLayer & collisionMask) == 0x0))
                        {
                            continue;
                        }

                        valid = false;
                        break;
                    }

                    if (!valid)
                        continue;

                    targetTile = neighbor;
                    break;
                }

                component.TargetTile ??= targetTile;
            }

            var elapsed = _timing.CurTime - component.NextJuke;

            // Finished juke, reset timer.
            if (elapsed.TotalSeconds > component.JukeDuration ||
                currentTile == component.TargetTile)
            {
                component.TargetTile = null;
                component.NextJuke = _timing.CurTime + TimeSpan.FromSeconds(component.JukeDuration);
                return;
            }

            var targetCoords = _mapSystem.GridTileToWorld(args.Transform.GridUid.Value, grid, component.TargetTile.Value);
            var targetDir = (targetCoords.Position - args.WorldPosition);
            targetDir = args.OffsetRotation.RotateVec(targetDir);
            const float weight = 1f;
            var norm = targetDir.Normalized();

            for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
            {
                var result = -Vector2.Dot(norm, NPCSteeringSystem.Directions[i]) * weight;

                if (result < 0f)
                    continue;

                args.Steering.Interest[i] = MathF.Max(args.Steering.Interest[i], result);
            }

            args.Steering.CanSeek = false;
        }

        if (component.JukeType == JukeType.Away)
        {
            // TODO: Ranged away juking
            if (_npcMeleeQuery.TryGetComponent(uid, out var melee))
            {
                if (!_melee.TryGetWeapon(uid, out var weaponUid, out var weapon))
                    return;

                if (!HasComp<TransformComponent>(melee.Target))
                    return;

                var cdRemaining = weapon.NextAttack - _timing.CurTime;
                var attackCooldown = TimeSpan.FromSeconds(1f / _melee.GetAttackRate(weaponUid, uid, weapon));

                // Might as well get in range.
                if (cdRemaining < attackCooldown * 0.45f)
                    return;

                // If we get whacky boss mobs might need nearestpos that's more of a PITA
                // so will just use this for now.
                var obstacleDirection = _ksPlanetWrap.Delta(new Robust.Shared.Map.MapCoordinates(args.WorldPosition, args.Transform.MapID), _transform.GetMapCoordinates(melee.Target)); // KS14: _transform.GetWorldPosition(melee.Target) - args.WorldPosition; across a wrapping planet's seam if nearer

                if (obstacleDirection == Vector2.Zero)
                {
                    obstacleDirection = _random.NextVector2();
                }

                // If they're moving away then pursue anyway.
                // If just hit then always back up a bit.
                if (cdRemaining < attackCooldown * 0.90f &&
                    _physicsQuery.TryGetComponent(melee.Target, out var targetPhysics) &&
                    Vector2.Dot(targetPhysics.LinearVelocity, obstacleDirection) > 0f)
                {
                    return;
                }

                if (cdRemaining < TimeSpan.FromSeconds(1f / _melee.GetAttackRate(weaponUid, uid, weapon)) * 0.45f)
                    return;

                // TODO: Probably add in our bounds and target bounds for ideal distance.
                var idealDistance = weapon.Range * 4f;
                var obstacleDistance = obstacleDirection.Length();

                if (obstacleDistance > idealDistance || obstacleDistance == 0f)
                {
                    // Don't want to get too far.
                    return;
                }

                obstacleDirection = args.OffsetRotation.RotateVec(obstacleDirection);
                var norm = obstacleDirection.Normalized();

                var weight = obstacleDistance <= args.Steering.Radius
                    ? 1f
                    : (idealDistance - obstacleDistance) / idealDistance;

                for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
                {
                    var result = -Vector2.Dot(norm, NPCSteeringSystem.Directions[i]) * weight;

                    if (result < 0f)
                        continue;

                    args.Steering.Interest[i] = MathF.Max(args.Steering.Interest[i], result);
                }
            }
            // KS14: ANK start: ranged juking
            else if (_npcRangedQuery.TryGetComponent(uid, out var rangedCombatComponent))
            {
                // Holding fire for a squadmate in its way, or on top of it: the juke would keep it from walking to the new spot it
                //      is given for that, and the two of them stood where they were, neither shooting.
                if (_npcSquadFireLaneSystem.IsHoldingFire(uid))
                    return;

                if (!TryComp(rangedCombatComponent.Target, out TransformComponent? targetTransformComponent) ||
                    !_gunSystem.TryGetGun(uid, out var gunEntity))
                    return;

                var targetWorldPosition = _transform.GetWorldPosition(rangedCombatComponent.Target);

                // If we get whacky boss mobs might need nearestpos that's more of a PITA
                // so will just use this for now.
                // Across a wrapping planet's seam if nearer.
                var targetOffset = _ksPlanetWrap.Delta(new Robust.Shared.Map.MapCoordinates(args.WorldPosition, args.Transform.MapID), new Robust.Shared.Map.MapCoordinates(targetWorldPosition, args.Transform.MapID));
                if (targetOffset == Vector2.Zero)
                    targetOffset = _random.NextVector2();

                // If they're moving away then pursue anyway.
                // If just hit then always back up a bit.
                if (_physicsQuery.TryGetComponent(rangedCombatComponent.Target, out var targetPhysics) &&
                    Vector2.Dot(targetPhysics.LinearVelocity, targetOffset) > 0f)
                    return;

                // The 4.5x stand-off margin is for single projectiles, where it keeps precise guns back. For pellets,
                //      the coverage factor already reads as the share of pellets that hit, so it is used as-is -
                //      with the margin, a shotgunner never came within shotgun range.
                var (shotSpread, shotProjectiles) = GetShotSpread(gunEntity);
                var idealDistance = GetDesiredFiringDistance(rangedCombatComponent.Target, shotSpread, 1.8f) *
                    (shotProjectiles > 1 ? 1f : 4.5f);

                // An NPC meant to fight up close does not back off to its gun's ideal range, however accurate it is.
                if (component.KsMaxFiringDistance is { } maxFiringDistance)
                    idealDistance = MathF.Min(idealDistance, maxFiringDistance);
                if (idealDistance == 0f)
                    return;

                var targetDistance = targetOffset.Length();
                targetOffset = args.OffsetRotation.RotateVec(targetOffset);

                // this is just targetOffset.Normalized() but without calculating Length again
                var targetUnitDirection = new Vector2(targetOffset.X / targetDistance, targetOffset.Y / targetDistance);
                var weight = targetDistance <= args.Steering.Radius
                    ? 1f
                    : (idealDistance - targetDistance) / idealDistance;
                weight = KsGetBandedJukeWeight(component, weight, targetDistance, idealDistance, args.Steering.Radius); // KS14: holds anywhere in a band it keeps

                var anythingDone = false;
                var shotMask = _npcLineOfFireSystem.GetShotMask(uid); // KS14
                for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
                {
                    var result = -Vector2.Dot(targetUnitDirection, NPCSteeringSystem.Directions[i]) * weight;
                    if (result < 0f)
                        continue;

                    // We shouldn't go somewhere which will lose sight of the target
                    // Assumes tile size is 1f
                    var interestDirection = new Angle(i * SharedNPCSteeringSystem.InterestRadians).ToVec();
                    var interestWorldPosition = interestDirection + args.WorldPosition;
                    if (!_npcLineOfFireSystem.IsClear(
                        new Robust.Shared.Map.MapCoordinates(interestWorldPosition, targetTransformComponent.MapID),
                        new Robust.Shared.Map.MapCoordinates(targetWorldPosition, targetTransformComponent.MapID),
                        shotMask,
                        rangedCombatComponent.Target)) // KS14: what its gun can shoot through, not what stops a hand; a turret is not in the way of a shot at itself
                    {
                        continue;
                    }

                    // dont short-circuit this
                    if (!anythingDone)
                        anythingDone = result > args.Steering.Interest[i];

                    args.Steering.Interest[i] = MathF.Max(args.Steering.Interest[i], result);
                }

                // If no or barely any juking was done, don't cancel seeking
                if (!anythingDone &&
                    !KsTryStrafe(component, ref args, targetUnitDirection, new Robust.Shared.Map.MapCoordinates(targetWorldPosition, targetTransformComponent.MapID), shotMask, rangedCombatComponent.Target)) // KS14: sidestep instead of standing still
                    return;
            }
            // KS14: ANK end

            args.Steering.CanSeek = false;
        }
    }
}
