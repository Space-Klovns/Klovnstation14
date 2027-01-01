using System.Numerics; // KS14
using Content.Server.NPC.Components;
using Content.Shared.CombatMode;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCCombatSystem
{
    [Dependency] private SharedCombatModeSystem _combat = default!;
    [Dependency] private RotateToFaceSystem _rotate = default!;

    [Dependency] private EntityQuery<CombatModeComponent> _combatQuery = default!;
    [Dependency] private EntityQuery<NPCSteeringComponent> _steeringQuery = default!;
    [Dependency] private EntityQuery<RechargeBasicEntityAmmoComponent> _rechargeQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;

    // TODO: Don't predict for hitscan
    internal /* KS14: private -> internal, KsNpcAimSystem leads by it */ const float ShootSpeed = 20f;

    /// <summary>
    /// Cooldown on raycasting to check LOS.
    /// </summary>
    public const float UnoccludedCooldown = 0.1f; // KS14: 0.2f -> 0.1f, loses a target behind cover sooner

    private void InitializeRanged()
    {
        SubscribeLocalEvent<NPCRangedCombatComponent, ComponentStartup>(OnRangedStartup);
        SubscribeLocalEvent<NPCRangedCombatComponent, ComponentShutdown>(OnRangedShutdown);
    }

    private void OnRangedStartup(EntityUid uid, NPCRangedCombatComponent component, ComponentStartup args)
    {
        if (TryComp<CombatModeComponent>(uid, out var combat))
        {
            _combat.SetInCombatMode(uid, true, combat);
        }
        else
        {
            component.Status = CombatStatus.Unspecified;
        }
    }

    private void OnRangedShutdown(EntityUid uid, NPCRangedCombatComponent component, ref ComponentShutdown args)
    {
        if (TryComp<CombatModeComponent>(uid, out var combat))
        {
            _combat.SetInCombatMode(uid, false, combat);
        }

        KsOnRangedShutdown(uid); // KS14: clear lock-on and laser sight
    }

    private void UpdateRanged(float frameTime)
    {
        var query = EntityQueryEnumerator<NPCRangedCombatComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (comp.Status == CombatStatus.Unspecified)
            {
                // KS14 start: drop lock-on and targeting laser
                KsStopTargeting(uid);
                // KS14 end
                continue;
            }

            if (_steeringQuery.TryGetComponent(uid, out var steering) && steering.Status == SteeringStatus.NoPath)
            {
                comp.Status = CombatStatus.TargetUnreachable;
                comp.ShootAccumulator = 0f;
                KsStopTargeting(uid); // KS14: drop lock-on and targeting laser
                continue;
            }

            if (!_xformQuery.TryGetComponent(comp.Target, out var targetXform) ||
                !_physicsQuery.TryGetComponent(comp.Target, out var targetBody))
            {
                comp.Status = CombatStatus.TargetUnreachable;
                comp.ShootAccumulator = 0f;
                KsStopTargeting(uid); // KS14: drop lock-on and targeting laser
                continue;
            }

            if (targetXform.MapID != xform.MapID)
            {
                comp.Status = CombatStatus.TargetUnreachable;
                comp.ShootAccumulator = 0f;
                KsStopTargeting(uid); // KS14: drop lock-on and targeting laser
                continue;
            }

            if (_combatQuery.TryGetComponent(uid, out var combatMode))
            {
                _combat.SetInCombatMode(uid, true, combatMode);
            }

            if (!_gun.TryGetGun(uid, out var gun))
            {
                comp.Status = CombatStatus.NoWeapon;
                comp.ShootAccumulator = 0f;
                KsStopTargeting(uid); // KS14: drop lock-on and targeting laser
                continue;
            }

            var ammoEv = new GetAmmoCountEvent();
            RaiseLocalEvent(gun, ref ammoEv);

            if (ammoEv.Count == 0)
            {
                // Recharging then?
                if (_rechargeQuery.HasComponent(gun))
                {
                    KsUpdateSight(uid, comp.Target, false); // KS14: not shooting, so no visible target: laser off, lock grace applies
                    continue;
                }

                comp.Status = CombatStatus.Unspecified;
                comp.ShootAccumulator = 0f;
                KsStopTargeting(uid); // KS14: drop lock-on and targeting laser
                continue;
            }

            comp.LOSAccumulator -= frameTime;

            var worldPos = _transform.GetWorldPosition(xform);
            var targetPos = KsGetTargetPosition(comp.Target, _transform.GetWorldPosition(targetXform)); // KS14: a light is hit at its fixture, not its tile's middle
            targetPos = _ksPlanetWrap.NearestImage(new MapCoordinates(worldPos, xform.MapID), new MapCoordinates(targetPos, xform.MapID)).Position; // KS14: across a wrapping planet's seam if nearer

            // We'll work out the projected spot of the target and shoot there instead of where they are.
            var distance = (targetPos - worldPos).Length();
            var oldInLos = comp.TargetInLOS;

            // TODO: Should be doing these raycasts in parallel
            // Ideally we'd have 2 steps, 1. to go over the normal details for shooting and then 2. to handle beep / rotate / shoot
            if (comp.LOSAccumulator < 0f)
            {
                comp.LOSAccumulator += UnoccludedCooldown;

                // KS14 start: not a fixed mask: what this gun's shot would hit. See NpcLineOfFireSystem. Every mob is on the
                //      Opaque layer, and a body on the floor hides nothing and lets rounds and beams pass: IsLyingMob
                if (comp.KsHoldFireWhenBlocked)
                {
                    // Sight, then shot: what hides the target, then whether a round would get to it
                    comp.TargetInLOS = _npcLineOfFireSystem.InSight /* KS14: _interaction.InRangeUnobstructed with CollisionGroup.Opaque -> a vehicle by any part of its hull */(uid, comp.Target, distance + 0.1f,
                        comp.KsStandingMobsBlockSight ? _npcLineOfFireSystem.IsLyingMob : _npcLineOfFireSystem.IsMob);
                    comp.KsTargetInLineOfFire = comp.TargetInLOS &&
                        _npcLineOfFireSystem.CanRoundReach(uid, comp.Target); // the same check that picks its target: KsTargetInLineOfFireCon
                }
                else
                {
                    comp.TargetInLOS = comp.UseOpaqueForLOSChecks
                        ? _interaction.InRangeUnobstructed(uid, comp.Target, distance + 0.1f, CollisionGroup.Opaque,
                            predicate: _npcLineOfFireSystem.IsLyingMob)
                        : _npcLineOfFireSystem.HasLineOfFire(uid, comp.Target, distance + 0.1f);
                }

                // Only when looked at anew: until then, the answer may be the last target's
                if (comp.TargetInLOS)
                    comp.KsLastTargetInLos = comp.Target;
                // KS14 end
            }

            KsUpdateSight(uid, comp.Target, comp.TargetInLOS); // KS14: lock-on and laser sight

            if (!comp.TargetInLOS)
            {
                comp.ShootAccumulator = 0f;
                comp.Status = CombatStatus.NotInSight;

                if (TryComp(uid, out steering))
                {
                    steering.ForceMove = true;
                }

                continue;
            }

            if (!oldInLos && comp.SoundTargetInLOS != null)
            {
                _audio.PlayPvs(comp.SoundTargetInLOS, uid);
            }

            comp.ShootAccumulator += frameTime;

            // KS14 start: turrets with aim tracking keep aiming while waiting to shoot
            var ksAimDone = false;
            var ksAimed = false;
            var targetSpot = Vector2.Zero;

            if (_aimTrackingQuery.TryComp(uid, out var ksTracking) && ksTracking.RotateWhileWaiting)
            {
                ksAimed = KsTryAim(uid, comp, xform, targetBody, targetPos, worldPos, distance, frameTime, out targetSpot);
                ksAimDone = true;
            }
            // KS14 end

            if (comp.ShootAccumulator < comp.ShootDelay)
            {
                continue;
            }

            // KS14: lead the target and rotate (tracking-aware); original inline code moved to KsTryAim
            // var mapVelocity = targetBody.LinearVelocity;
            // var targetSpot = targetPos + mapVelocity * distance / ShootSpeed;
            // var goalRotation = (targetSpot - worldPos).ToWorldAngle();
            // var rotationSpeed = comp.RotationSpeed;
            // if (!_rotate.TryRotateTo(uid, goalRotation, frameTime, comp.AccuracyThreshold, rotationSpeed?.Theta ?? double.MaxValue, xform)) continue;
            // KS14 start
            if (!ksAimDone)
                ksAimed = KsTryAim(uid, comp, xform, targetBody, targetPos, worldPos, distance, frameTime, out targetSpot);

            if (!ksAimed)
                continue;

            // Seen but a round would not get there, through glass, say: keep aiming and tracking, hold fire, carry on
            if (comp.KsHoldFireWhenBlocked && !comp.KsTargetInLineOfFire)
            {
                comp.Status = CombatStatus.KsShotBlocked;
                continue;
            }
            // KS14 end

            // TODO: LOS
            // TODO: Ammo checks
            // TODO: Burst fire
            // TODO: Cycling
            // Max rotation speed

            // TODO: Check if we can face

            if (!Enabled || !_gun.CanShoot(gun))
                continue;

            if (!_lockOnSystem.IsLocked(uid, comp.Target)) // KS14: must finish locking on before firing
                continue;

            if (!KsIsDrawn(uid, comp.Target) ||
                KsIsHesitating(uid) /* KS14: raid NPCs freeze a moment when a comrade drops (NPCCombatSystem.Klovn.Hesitate.cs) */) // KS14: raid NPCs shout and raise the weapon first (NPCCombatSystem.Klovn.Draw.cs)
                continue;

            if (_ksNpcBurstSystem.IsPausing(uid, distance)) // KS14: raid NPCs fire in bursts at range (NPCCombatSystem.Klovn.Burst.cs); still aiming
                continue;

            // KS14: barely seen in the dark, the aim goes astray. Before the clear-shot check below, so it judges the shot
            //      as it will really go (NPCCombatSystem.Klovn.DarkAim.cs)
            KsApplyDarkAim(uid, comp.Target, worldPos, ref targetSpot);
            KsApplyAimError(uid, comp.Target, targetBody, distance, worldPos, gun.Comp.NextFire, ref targetSpot); // KS14: raid NPCs miss like people (Klovn.AimError.cs)

            // KS14 start: never where a round could hit a friend, nor from on top of one: at whatever side of the target's body
            //      is clear, if any, or not at all. Held long enough, the gun gives way for a new spot. Only once the gun can
            //      fire, so the lookup is once a shot.
            if (gun.Comp.NextFire <= _timing.CurTime)
            {
                if (!_npcSquadFireLaneSystem.TryGetClearShot(uid,
                        new MapCoordinates(worldPos, xform.MapID),
                        new MapCoordinates(targetSpot, xform.MapID),
                        KsGetTargetRadius(comp.Target), // KS14: a light is the same shot as any other, with little to spare
                        out var clearShot))
                {
                    if (_npcSquadFireLaneSystem.NoteHeldFire(uid))
                        comp.Status = CombatStatus.KsFriendInTheWay;

                    // A turret cannot go elsewhere to shoot from: it keeps aiming until the friend is out of the way
                    if (comp.KsHoldFireWhenBlocked)
                        comp.Status = CombatStatus.KsShotBlocked;

                    continue;
                }

                _npcSquadFireLaneSystem.NoteClearShot(uid);
                targetSpot = clearShot.Position;
            }
            // KS14 end

            EntityCoordinates targetCordinates;

            if (_map.TryFindGridAt(xform.MapID, targetPos, out var gridUid, out var mapGrid))
            {
                targetCordinates = new EntityCoordinates(gridUid, _map.WorldToLocal(gridUid, mapGrid, targetSpot));
            }
            else
            {
                targetCordinates = new EntityCoordinates(xform.MapUid!.Value, targetSpot);
            }

            comp.Status = CombatStatus.Normal;

            if (gun.Comp.NextFire > _timing.CurTime)
            {
                continue; // KS14: was return, which skipped every NPC after this one for the tick
            }

            if (!KsTryTakeFireTurn(uid, comp.Target)) // KS14: raid NPCs take turns to shoot one target (NPCCombatSystem.Klovn.FireTurn.cs)
                continue;

            // KS14 start: a round that went counts into the burst
            var ksNextFireBefore = gun.Comp.NextFire;
            _gun.AttemptShoot(uid, gun, targetCordinates, comp.Target);
            if (gun.Comp.NextFire > ksNextFireBefore && !gun.Comp.LastShotWasEmpty) // a dry click is not a round
                _ksNpcBurstSystem.NoteShot(uid, distance);
            // KS14 end
            //comp.ShootAccumulator = 0f; // KS14: Repurpose ShootAccumulator to be used for the LOS delay, instead of artificially capping mob firerate
        }
    }
}
