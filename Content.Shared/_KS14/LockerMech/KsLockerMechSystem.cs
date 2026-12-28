using System.Numerics;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Gravity;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mech.Components;
using Content.Shared.Mech.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.LockerMech;

/// <summary>
/// Runs the tension belt wind-up and applies impact. The pilot's client predicts its own motion,
/// energy and recovery; victims are only ever hit by the server.
/// </summary>
public sealed partial class KsLockerMechSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedMechSystem _mechSystem = default!;
    [Dependency] private SharedGravitySystem _gravitySystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private VehicleSystem _vehicleSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    [Dependency] private INetManager _net = default!;

    private readonly HashSet<EntityUid> _blocked = new();

    [SubscribeLocalEvent]
    private void OnKsLockerTipAction(Entity<KsLockerMechComponent> entity, ref KsLockerTipActionEvent ev)
    {
        if (ev.Handled || !TryGetTipLanding(entity, ev.Performer, ev.Target, out _, out var landing))
            return;

        // The pilot is inside the chassis; BreakOnMove tracks it as the pilot's effective mover.
        var attempt = new DoAfterArgs(EntityManager, ev.Performer, entity.Comp.WindUp,
            new KsLockerTipDoAfterEvent(GetNetCoordinates(landing)), entity)
        {
            BreakOnMove = true,
            MovementThreshold = 0.1f,
        };
        if (!_doAfterSystem.TryStartDoAfter(attempt))
            return;

        ev.Handled = true;
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-locker-mech-tip-warning", ("mech", entity.Owner)),
            entity.Owner, recipient: ev.Performer);
    }

    [SubscribeLocalEvent]
    private void OnKsLockerTipDoAfter(Entity<KsLockerMechComponent> entity, ref KsLockerTipDoAfterEvent ev)
    {
        // Revalidate against the live map. The pilot, cell, and landing spot can change during the wind-up.
        // The landing itself is NOT re-clamped: ev.Landing already holds the server's start-time landing, and
        // re-clamping against the (predicted, lerped) live mech position would diverge from the server's and
        // make the predicted teleport snap back.
        if (ev.Cancelled || ev.Handled ||
            !TryGetTipLanding(entity, ev.User, GetCoordinates(ev.Landing), out var mech, out var landing,
                clamp: false))
        {
            return;
        }

        ev.Handled = true;

        // Revalidate + spend energy atomically (predicted-safe: networked Energy + Dirty).
        if (!_mechSystem.TryChangeEnergy(entity, -entity.Comp.EnergyCost, mech))
            return;

        // ---- Predicted (client + server): the pilot's instant feel ----
        var toppleVector = _transformSystem.ToMapCoordinates(landing).Position - _transformSystem.GetWorldPosition(entity.Owner);
        entity.Comp.ToppledAt = _gameTiming.CurTime;
        entity.Comp.ToppleDirection = toppleVector.ToAngle();
        Dirty(entity);

        _transformSystem.SetCoordinates(entity.Owner, landing);
        // Snap the teleport: the client render-lerps any sub-2-tile move, so restart the lerp from the
        // landed position and reset the velocity, otherwise the mech slides part-way back toward the
        // pre-topple spot when the server's buffered state arrives (matches KsPortalCrossingSystem).
        if (_physicsQuery.TryComp(entity.Owner, out var body))
            _physicsSystem.SetLinearVelocity(entity.Owner, Vector2.Zero, body: body);
        var transform = Transform(entity.Owner);
        transform.ActivelyLerping = false;
        _transformSystem.SetLocalPositionRotation(entity.Owner, transform.LocalPosition, transform.LocalRotation, transform);

        // At the landing rather than on the mech, so a miss that destroys the mech doesn't cut the crash off.
        _audioSystem.PlayPredicted(entity.Comp.ToppleSound, landing, ev.User);

        // ---- Server-authoritative: self-stun + victims ----
        if (!_net.IsServer)
            return;

        // Server-authoritative self-stun: the pilot's stun gates the mech's movement through
        // InputMover.CanMove, so it round-trips through component state rather than being predicted.
        _stunSystem.TryAddStunDuration(ev.User, entity.Comp.Recovery);

        var victims = _lookupSystem.GetEntitiesInRange(landing, entity.Comp.VictimRange);
        var hit = false;
        foreach (var victim in victims)
        {
            if (victim == ev.User || !HasComp<MobStateComponent>(victim))
                continue;

            hit = true;
            _damageableSystem.ChangeDamage(victim, entity.Comp.Impact);
            _stunSystem.TryKnockdown(victim, entity.Comp.VictimKnockdown);
        }

        // An empty landing leaves the chassis and its occupant to take the impact.
        if (!hit)
            _damageableSystem.ChangeDamage(entity.Owner, entity.Comp.Miss);
    }

    private bool TryGetTipLanding(
        Entity<KsLockerMechComponent> entity,
        EntityUid pilot,
        EntityCoordinates target,
        out MechComponent mech,
        out EntityCoordinates landing,
        bool clamp = true)
    {
        landing = default;
        mech = default!;
        var uid = entity.Owner;
        if (!TryComp<MechComponent>(uid, out var component) || component.Broken || component.Energy < entity.Comp.EnergyCost ||
            _vehicleSystem.GetOperatorOrNull(uid) != pilot || _gravitySystem.IsWeightless(uid) ||
            !_transformSystem.IsValid(target) ||
            Transform(uid).GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid) ||
            Transform(target.EntityId).GridUid != gridUid)
        {
            return false;
        }

        landing = clamp ? ClampToTipRange(entity, target, gridUid) : target;

        var origin = _transformSystem.ToMapCoordinates(Transform(uid).Coordinates);
        var landingMap = _transformSystem.ToMapCoordinates(landing);
        if ((landingMap.Position - origin.Position).LengthSquared() <= 0.0001f ||
            !_mapSystem.TryGetTileRef(gridUid, grid, landing, out var tile) || _turfSystem.IsSpace(tile) ||
            IsLandingBlocked(landing, uid, entity.Comp.BlockingFallbackSize) ||
            !_interactionSystem.InRangeUnobstructed(uid, landing, range: 0f))
        {
            return false;
        }

        mech = component;
        return true;
    }

    private EntityCoordinates ClampToTipRange(Entity<KsLockerMechComponent> entity, EntityCoordinates target, EntityUid gridUid)
    {
        var origin = _transformSystem.ToMapCoordinates(Transform(entity.Owner).Coordinates);
        var targetMap = _transformSystem.ToMapCoordinates(target);
        if (targetMap.MapId != origin.MapId)
            return target;

        var delta = targetMap.Position - origin.Position;
        var length = delta.Length();
        if (length <= entity.Comp.TipRange || length <= 0f)
            return target;

        var clamped = origin.Position + delta / length * entity.Comp.TipRange;
        return _transformSystem.ToCoordinates(gridUid, new MapCoordinates(clamped, origin.MapId));
    }

    private bool IsLandingBlocked(EntityCoordinates landing, EntityUid mech, float fallbackSize)
    {
        var mapCoords = _transformSystem.ToMapCoordinates(landing);
        if (mapCoords.MapId == MapId.Nullspace)
            return true;

        var size = new Vector2(fallbackSize, fallbackSize);
        if (_fixturesQuery.TryComp(mech, out var fixtures) && _physicsQuery.TryComp(mech, out var body))
        {
            var mechBounds = _physicsSystem.GetWorldAABB(mech, fixtures, body);
            if (mechBounds.Width > 0f && mechBounds.Height > 0f)
                size = mechBounds.Size;
        }

        var box = Box2.CenteredAround(mapCoords.Position, size);
        _blocked.Clear();
        _lookupSystem.GetEntitiesIntersecting(mapCoords.MapId, box, _blocked,
            LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Sundries);

        foreach (var ent in _blocked)
        {
            if (ent == mech || !_fixturesQuery.TryComp(ent, out var entFixtures))
                continue;

            foreach (var fixture in entFixtures.Fixtures.Values)
            {
                if (fixture.Hard && (fixture.CollisionLayer & (int)CollisionGroup.MobMask) != 0)
                    return true;
            }
        }

        return false;
    }
}
