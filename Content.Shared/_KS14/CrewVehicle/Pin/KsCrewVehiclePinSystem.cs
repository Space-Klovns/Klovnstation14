using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._KS14.CrewVehicle.Ride;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Resist;
using Content.Shared._KS14.Carrying;
using Content.Shared._KS14.Grab;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     Crew vehicles pin people lying under them: a hull that has been at rest for a moment holds whoever lies under it
///         until it moves, they are pulled out from under it, or they break free. Nothing here is random.
/// </summary>
/// <remarks>
///     The server alone decides the pin and its release; they reach clients by state. Whoever is pinned can still be
///         grabbed and pulled: moving them out from under the hull ends the pin.
/// </remarks>
public sealed partial class KsCrewVehiclePinSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private AlertsSystem _alertsSystem = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StandingStateSystem _standingSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<BuckleComponent> _buckleQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehiclePinComponent> _pinQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehiclePinEscapedComponent> _escapedQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehiclePinnedComponent> _pinnedQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleRiderComponent> _riderQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<VehicleComponent> _vehicleQuery = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;

    private static readonly ProtoId<AlertPrototype> PinnedAlert = "KsCrewVehiclePinned";
    private static readonly LocId PinnedPopup = "ks-crew-vehicle-pinned-under";
    private static readonly LocId PinnedOthersPopup = "ks-crew-vehicle-pinned-others";
    private static readonly LocId PinnedWallPopup = "ks-crew-vehicle-pinned-wall";
    private static readonly LocId PinningPopup = "ks-crew-vehicle-pinning";
    private static readonly LocId EscapedWallPopup = "ks-crew-vehicle-pin-escaped-wall";
    private static readonly LocId EscapingWallPopup = "ks-crew-vehicle-pin-escaping-wall";
    private static readonly LocId WallExamineLine = "ks-crew-vehicle-pinned-wall-examine";
    private static readonly LocId ReleasedPopup = "ks-crew-vehicle-pin-released";
    private static readonly LocId EscapedPopup = "ks-crew-vehicle-pin-escaped";
    private static readonly LocId EscapingPopup = "ks-crew-vehicle-pin-escaping";
    private static readonly LocId ExamineLine = "ks-crew-vehicle-pinned-examine";

    private readonly HashSet<Entity<MobStateComponent>> _candidates = new();
    private readonly List<EntityUid> _released = new();
    private readonly List<EntityUid> _releasedHulls = new();

    /// <summary>
    ///     Whether <paramref name="mobUid"/> is pinned under any crew vehicle.
    /// </summary>
    public bool IsPinned(EntityUid mobUid)
    {
        return _pinnedQuery.TryComp(mobUid, out var pinned) && pinned.LifeStage <= ComponentLifeStage.Running;
    }

    /// <summary>
    ///     Whether <paramref name="mobUid"/> is pinned under <paramref name="hullUid"/>.
    /// </summary>
    public bool IsPinnedBy(EntityUid mobUid, EntityUid hullUid)
    {
        return _pinnedQuery.TryComp(mobUid, out var pinned) &&
               pinned.LifeStage <= ComponentLifeStage.Running &&
               pinned.UnderHulls.Contains(hullUid);
    }

    #region Pinned person

    [SubscribeLocalEvent]
    private void OnPinnedStartup(Entity<KsCrewVehiclePinnedComponent> mob, ref ComponentStartup args)
    {
        _actionBlockerSystem.UpdateCanMove(mob.Owner);
        if (_netManager.IsServer)
            _alertsSystem.ShowAlert(mob.Owner, PinnedAlert);
    }

    [SubscribeLocalEvent]
    private void OnPinnedShutdown(Entity<KsCrewVehiclePinnedComponent> mob, ref ComponentShutdown args)
    {
        if (_netManager.IsServer && mob.Comp.Escape != null)
            _doAfterSystem.Cancel(mob.Comp.Escape);

        if (TerminatingOrDeleted(mob.Owner))
            return;

        _actionBlockerSystem.UpdateCanMove(mob.Owner);
        if (_netManager.IsServer)
        {
            _alertsSystem.ClearAlert(mob.Owner, PinnedAlert);
            if (!mob.Comp.Escaped)
                _popupSystem.PopupEntity(KsPopupMessage.Create(ReleasedPopup), mob.Owner, mob.Owner);
        }
    }

    [SubscribeLocalEvent]
    private void OnPinnedCanMove(EntityUid uid, KsCrewVehiclePinnedComponent component, UpdateCanMoveEvent args)
    {
        // A by-value class event: the engine has Entity<T> handlers only for ref events.
        if (component.LifeStage <= ComponentLifeStage.Running)
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnPinnedStandUpAttempt(Entity<KsCrewVehiclePinnedComponent> mob, ref StandUpAttemptEvent args)
    {
        // Pressed against a wall they are on their feet and may stay so; only lying under a hull holds them down.
        if (mob.Comp.LifeStage <= ComponentLifeStage.Running && mob.Comp.UnderHulls.Count > 0)
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnPinnedBuckleAttempt(Entity<KsCrewVehiclePinnedComponent> mob, ref BuckleAttemptEvent args)
    {
        if (mob.Comp.LifeStage <= ComponentLifeStage.Running)
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnPinnedExamined(Entity<KsCrewVehiclePinnedComponent> mob, ref ExaminedEvent args)
    {
        // Whichever hull is first: all of them hold the person alike.
        var under = mob.Comp.UnderHulls.Count > 0;
        EntityUid hull = default;
        foreach (var hullUid in under ? mob.Comp.UnderHulls : mob.Comp.WallHulls)
        {
            hull = hullUid;
            break;
        }

        if (hull == default)
            return;

        using (args.PushKsGroup(nameof(KsCrewVehiclePinnedComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString(under ? ExamineLine : WallExamineLine, ("victim", mob.Owner), ("vehicle", hull)));
        }
    }

    #endregion

    #region Escape

    [SubscribeLocalEvent(after: [typeof(KsGrabSystem), typeof(KsFiremanCarrySystem)], before: [typeof(KsCuffResistSystem)])]
    private void OnResistAttempt(Entity<KsCrewVehiclePinnedComponent> mob, ref KsResistAttemptEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        TryStartEscape(mob);
    }

    [SubscribeLocalEvent]
    private void OnPinAlert(EntityUid uid, KsCrewVehiclePinnedComponent component, KsCrewVehiclePinAlertEvent args)
    {
        // A by-value class event, as above.
        if (args.Handled)
            return;

        args.Handled = true;
        TryStartEscape((uid, component));
    }

    private void TryStartEscape(Entity<KsCrewVehiclePinnedComponent> mob)
    {
        // Pin and escape are the server's; the bar reaches the client by state.
        if (_netManager.IsClient ||
            mob.Comp.Escape != null && _doAfterSystem.GetStatus(mob.Comp.Escape) == DoAfterStatus.Running)
        {
            return;
        }

        var duration = TimeSpan.Zero;
        var breakDamage = 0f;
        foreach (var hullUid in mob.Comp.UnderHulls)
        {
            if (!_pinQuery.TryComp(hullUid, out var pinComponent))
                continue;

            // The longest of them: every hull has to be got out from under.
            duration = TimeSpan.FromTicks(Math.Max(duration.Ticks, pinComponent.UnderEscapeTime.Ticks));
            breakDamage = Math.Max(breakDamage, pinComponent.EscapeBreakDamage);
        }

        foreach (var hullUid in mob.Comp.WallHulls)
        {
            if (!_pinQuery.TryComp(hullUid, out var pinComponent))
                continue;

            duration = TimeSpan.FromTicks(Math.Max(duration.Ticks, pinComponent.WallEscapeTime.Ticks));
            breakDamage = Math.Max(breakDamage, pinComponent.EscapeBreakDamage);
        }

        var args = new DoAfterArgs(EntityManager, mob.Owner, duration, new KsCrewVehiclePinEscapeDoAfterEvent(), mob.Owner)
        {
            BreakOnMove = false,
            BreakOnDamage = true,
            DamageThreshold = breakDamage,
            RequireCanInteract = false,
            NeedHand = false,
        };

        if (_doAfterSystem.TryStartDoAfter(args, out var id))
        {
            mob.Comp.Escape = id;
            _popupSystem.PopupEntity(KsPopupMessage.Create(mob.Comp.UnderHulls.Count > 0 ? EscapingPopup : EscapingWallPopup), mob.Owner, mob.Owner);
        }
    }

    [SubscribeLocalEvent]
    private void OnEscapeDoAfter(EntityUid uid, KsCrewVehiclePinnedComponent component, KsCrewVehiclePinEscapeDoAfterEvent args)
    {
        // A by-value class event, as above.
        Entity<KsCrewVehiclePinnedComponent> mob = (uid, component);
        mob.Comp.Escape = null;
        if (args.Cancelled || args.Handled || _netManager.IsClient)
            return;

        args.Handled = true;
        var escaped = EnsureComp<KsCrewVehiclePinEscapedComponent>(mob.Owner);
        foreach (var hullUid in mob.Comp.UnderHulls)
        {
            escaped.Hulls.Add(hullUid);
        }

        foreach (var hullUid in mob.Comp.WallHulls)
        {
            if (_pinQuery.TryComp(hullUid, out var pinComponent))
                escaped.WallUntil = TimeSpan.FromTicks(Math.Max(escaped.WallUntil.Ticks, (_gameTiming.CurTime + pinComponent.EscapeGraceTime).Ticks));
        }

        _popupSystem.PopupEntity(KsPopupMessage.Create(mob.Comp.UnderHulls.Count > 0 ? EscapedPopup : EscapedWallPopup),
            mob.Owner, mob.Owner);
        mob.Comp.Escaped = true;
        RemComp<KsCrewVehiclePinnedComponent>(mob.Owner);
    }

    #endregion

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Pin and release are the server's, as for run-over's release.
        if (_netManager.IsClient)
            return;

        var now = _gameTiming.CurTime;
        var hullQuery = EntityQueryEnumerator<KsCrewVehiclePinComponent, PhysicsComponent, TransformComponent>();
        while (hullQuery.MoveNext(out var hullUid, out var pinComponent, out var body, out var hullTransform))
        {
            // A hull turning or sliding by teleport has no speed, so the pose counts as well.
            if (body.LinearVelocity.LengthSquared() > pinComponent.RestSpeed * pinComponent.RestSpeed ||
                pinComponent.RestPose is { } restPose &&
                HasMovedFrom(restPose, hullTransform, pinComponent))
            {
                pinComponent.RestSince = null;
                pinComponent.RestPose = null;
                continue;
            }

            if (pinComponent.RestSince == null)
            {
                pinComponent.RestSince = now;
                pinComponent.RestPose = (hullTransform.LocalPosition, hullTransform.LocalRotation);
            }

            if (now - pinComponent.RestSince.Value < pinComponent.RestTime || now < pinComponent.NextCheck)
                continue;

            pinComponent.NextCheck = now + pinComponent.CheckInterval;
            PinUnder((hullUid, pinComponent), hullTransform);
        }

        _released.Clear();
        var pinnedQuery = EntityQueryEnumerator<KsCrewVehiclePinnedComponent, TransformComponent>();
        while (pinnedQuery.MoveNext(out var mobUid, out var pinnedComponent, out var mobTransform))
        {
            if (pinnedComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            _releasedHulls.Clear();
            foreach (var hullUid in pinnedComponent.UnderHulls)
            {
                if (ShouldRelease(mobUid, mobTransform, hullUid, pinnedComponent))
                    _releasedHulls.Add(hullUid);
            }

            var changed = _releasedHulls.Count > 0;
            foreach (var hullUid in _releasedHulls)
            {
                ReleaseUnder(pinnedComponent, hullUid);
            }


            changed |= pinnedComponent.WallHulls.RemoveWhere(hullUid => ShouldReleaseWall(mobUid, mobTransform, hullUid)) > 0;
            if (pinnedComponent.UnderHulls.Count + pinnedComponent.WallHulls.Count == 0 || !CanStillBePinned(mobUid))
            {
                _released.Add(mobUid);
                continue;
            }

            if (changed)
                Dirty(mobUid, pinnedComponent);

            if (pinnedComponent.WallHulls.Count > 0 && now >= pinnedComponent.NextDamage)
                HurtAgainstWall(mobUid, pinnedComponent, now);
        }

        // Removed after the enumeration.
        foreach (var mobUid in _released)
        {
            RemComp<KsCrewVehiclePinnedComponent>(mobUid);
        }

        _released.Clear();
        var escapedQuery = EntityQueryEnumerator<KsCrewVehiclePinEscapedComponent, TransformComponent>();
        while (escapedQuery.MoveNext(out var mobUid, out var escapedComponent, out var mobTransform))
        {
            escapedComponent.Hulls.RemoveWhere(hullUid => !IsUnderFootprint(mobUid, mobTransform, hullUid));
            if (escapedComponent.Hulls.Count == 0 && now >= escapedComponent.WallUntil)
                _released.Add(mobUid);
        }

        foreach (var mobUid in _released)
        {
            RemComp<KsCrewVehiclePinEscapedComponent>(mobUid);
        }

        _released.Clear();
    }

    /// <summary>
    ///     A driven hull presses a standing mob it is carrying against something that won't give (the carry controller
    ///         has stopped the hull). Pins it there until the hull backs off. Server only.
    /// </summary>
    public void NotifyWallContact(Entity<KsCrewVehiclePinComponent> hull, EntityUid mobUid)
    {
        if (_netManager.IsClient ||
            IsWallPinnedBy(mobUid, hull.Owner) ||
            _standingSystem.IsDown(mobUid) ||
            !CanStillBePinned(mobUid) ||
            _escapedQuery.TryComp(mobUid, out var escaped) && _gameTiming.CurTime < escaped.WallUntil)
        {
            return;
        }

        var wasPinned = IsPinned(mobUid);
        var pinned = EnsureComp<KsCrewVehiclePinnedComponent>(mobUid);
        pinned.WallHulls.Add(hull.Owner);
        if (!wasPinned)
            pinned.NextDamage = _gameTiming.CurTime + hull.Comp.DamageInterval;

        Dirty(mobUid, pinned);
        if (wasPinned)
            return;

        _popupSystem.PopupEntity(KsPopupMessage.Create(PinnedWallPopup, ("vehicle", hull.Owner)),
            KsPopupMessage.Create(PinnedOthersPopup, ("vehicle", hull.Owner), ("victim", mobUid)),
            mobUid, mobUid, PopupType.MediumCaution);

        if (_vehicleQuery.CompOrNull(hull.Owner)?.Operator is { } driverUid)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(PinningPopup, ("victim", mobUid)), driverUid, driverUid);
        }
    }

    /// <summary>
    ///     Whether <paramref name="mobUid"/> is pressed against something by <paramref name="hullUid"/>.
    /// </summary>
    public bool IsWallPinnedBy(EntityUid mobUid, EntityUid hullUid)
    {
        return _pinnedQuery.TryComp(mobUid, out var pinned) &&
               pinned.LifeStage <= ComponentLifeStage.Running &&
               pinned.WallHulls.Contains(hullUid);
    }

    private bool ShouldReleaseWall(EntityUid mobUid, TransformComponent mobTransform, EntityUid hullUid)
    {
        if (TerminatingOrDeleted(hullUid) ||
            !_pinQuery.TryComp(hullUid, out var pinComponent) ||
            Transform(hullUid).MapUid != mobTransform.MapUid ||
            _standingSystem.IsDown(mobUid))
        {
            return true;
        }

        return !_physicsSystem.TryGetDistance(hullUid, mobUid, out var gap) || gap > pinComponent.WallReleaseGap;
    }

    private void HurtAgainstWall(EntityUid mobUid, KsCrewVehiclePinnedComponent pinned, TimeSpan now)
    {
        var interval = TimeSpan.Zero;
        foreach (var hullUid in pinned.WallHulls)
        {
            if (!_pinQuery.TryComp(hullUid, out var pinComponent))
                continue;

            interval = TimeSpan.FromTicks(Math.Max(interval.Ticks, pinComponent.DamageInterval.Ticks));
            if (pinComponent.WallDamage != null)
            {
                // Not an interruption: the pin hurting them mustn't keep them from escaping it.
                _damageableSystem.TryChangeDamage(mobUid, pinComponent.WallDamage, interruptsDoAfters: false,
                    origin: _vehicleQuery.CompOrNull(hullUid)?.Operator ?? hullUid);
            }
        }

        pinned.NextDamage = now + interval;
    }

    private void PinUnder(Entity<KsCrewVehiclePinComponent> hull, TransformComponent hullTransform)
    {
        if (!TryGetFootprint(hull, out var bounds))
            return;

        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(hullTransform);
        var worldBounds = new Box2Rotated(bounds.Enlarged(-hull.Comp.FootprintMargin).Translated(hullPosition),
            hullRotation, hullPosition);
        _candidates.Clear();
        _entityLookupSystem.GetEntitiesIntersecting(hullTransform.MapID, worldBounds, _candidates);

        foreach (var candidate in _candidates)
        {
            var mobUid = candidate.Owner;
            if (!CanBePinned(mobUid) || IsPinnedBy(mobUid, hull.Owner) ||
                _escapedQuery.TryComp(mobUid, out var escaped) && escaped.Hulls.Contains(hull.Owner) ||
                !KsCrewVehicleHullFrame.IsInsideFootprint(bounds, hull.Comp.FootprintMargin, hullPosition, hullRotation,
                    _transformSystem.GetWorldPosition(mobUid)))
            {
                continue;
            }

            Pin(mobUid, hull, hullTransform);
        }

        _candidates.Clear();
    }

    private void Pin(EntityUid mobUid, Entity<KsCrewVehiclePinComponent> hull, TransformComponent hullTransform)
    {
        var wasPinned = IsPinned(mobUid);
        var pinned = EnsureComp<KsCrewVehiclePinnedComponent>(mobUid);
        pinned.UnderHulls.Add(hull.Owner);
        pinned.Poses[hull.Owner] = (hullTransform.LocalPosition, hullTransform.LocalRotation);
        Dirty(mobUid, pinned);

        if (wasPinned)
            return;

        _popupSystem.PopupEntity(KsPopupMessage.Create(PinnedPopup, ("vehicle", hull.Owner)),
            KsPopupMessage.Create(PinnedOthersPopup, ("vehicle", hull.Owner), ("victim", mobUid)),
            mobUid, mobUid, PopupType.MediumCaution);
    }

    private bool CanBePinned(EntityUid mobUid)
    {
        return CanStillBePinned(mobUid) && _standingSystem.IsDown(mobUid);
    }

    /// <summary>
    ///     Alive and not critical, not riding, not buckled. A pin doesn't need them to stay down: it stops them standing.
    /// </summary>
    private bool CanStillBePinned(EntityUid mobUid)
    {
        return !TerminatingOrDeleted(mobUid) &&
               _mobStateSystem.IsAlive(mobUid) &&
               !_riderQuery.HasComp(mobUid) &&
               !(_buckleQuery.TryComp(mobUid, out var buckle) && buckle.Buckled);
    }

    private bool ShouldRelease(EntityUid mobUid, TransformComponent mobTransform, EntityUid hullUid, KsCrewVehiclePinnedComponent pinned)
    {
        if (TerminatingOrDeleted(hullUid) ||
            !_pinQuery.TryComp(hullUid, out var pinComponent) ||
            Transform(hullUid).MapUid != mobTransform.MapUid)
        {
            return true;
        }

        if (pinned.Poses.TryGetValue(hullUid, out var pose) && HasMovedFrom(pose, Transform(hullUid), pinComponent))
            return true;

        // Out from under it: dragged, thrown, teleported.
        return !IsUnderFootprint(mobUid, mobTransform, hullUid);
    }

    /// <summary>
    ///     Whether the hull is further from <paramref name="pose"/> than it may be, in position or angle.
    /// </summary>
    private static bool HasMovedFrom((Vector2 Position, Angle Rotation) pose, TransformComponent hullTransform, KsCrewVehiclePinComponent pinComponent)
    {
        return (hullTransform.LocalPosition - pose.Position).LengthSquared() >
               pinComponent.MoveReleaseDistance * pinComponent.MoveReleaseDistance ||
               Math.Abs(Angle.ShortestDistance(pose.Rotation, hullTransform.LocalRotation).Degrees) >
               pinComponent.MoveReleaseAngle.Degrees;
    }

    /// <summary>
    ///     A hull stops pinning them: it no longer holds them, and its pose is forgotten with it.
    /// </summary>
    private static void ReleaseUnder(KsCrewVehiclePinnedComponent pinned, EntityUid hullUid)
    {
        pinned.UnderHulls.Remove(hullUid);
        pinned.Poses.Remove(hullUid);
    }

    private bool IsUnderFootprint(EntityUid mobUid, TransformComponent mobTransform, EntityUid hullUid)
    {
        if (TerminatingOrDeleted(hullUid) ||
            !_pinQuery.TryComp(hullUid, out var pinComponent) ||
            Transform(hullUid).MapUid != mobTransform.MapUid ||
            !TryGetFootprint((hullUid, pinComponent), out var bounds))
        {
            return false;
        }

        var (hullPosition, hullRotation) = _transformSystem.GetWorldPositionRotation(hullUid);
        return KsCrewVehicleHullFrame.IsInsideFootprint(bounds, pinComponent.FootprintMargin, hullPosition, hullRotation,
            _transformSystem.GetWorldPosition(mobUid));
    }

    /// <summary>
    ///     The hull's footprint in its own frame: the bounds of its footprint fixture's shape.
    /// </summary>
    public bool TryGetFootprint(Entity<KsCrewVehiclePinComponent> hull, out Box2 bounds)
    {
        if (_fixturesQuery.TryComp(hull.Owner, out var fixtures) &&
            fixtures.Fixtures.TryGetValue(hull.Comp.Fixture, out var fixture))
        {
            bounds = fixture.Shape.ComputeAABB(new Robust.Shared.Physics.Transform(Vector2.Zero, 0f), 0);
            return true;
        }

        bounds = default;
        return false;
    }
}
