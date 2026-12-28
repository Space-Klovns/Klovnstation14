using System.Numerics;
using Content.Shared._KS14.CrewVehicle.Ride;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     Crew vehicles pin people lying under them: a hull that has been at rest for a moment holds whoever lies under it
///         until it moves, they are pulled out from under it, or they break free. Nothing here is random.
/// </summary>
/// <remarks>
///     Being pressed against a wall is <see cref="KsCrewVehicleWallPinSystem"/>'s, and breaking free
///         <see cref="KsCrewVehiclePinEscapeSystem"/>'s. The server alone decides the pin and its release; they reach
///         clients by state. Whoever is pinned can still be grabbed and pulled: moving them out from under the hull ends
///         the pin.
/// </remarks>
public sealed partial class KsCrewVehiclePinSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private AlertsSystem _alertsSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsCrewVehiclePinEscapeSystem _pinEscapeSystem = default!;
    [Dependency] private KsCrewVehicleWallPinSystem _wallPinSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StandingStateSystem _standingSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<BuckleComponent> _buckleQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehiclePinComponent> _pinQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehiclePinnedComponent> _pinnedQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehicleRiderComponent> _riderQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;

    private static readonly ProtoId<AlertPrototype> PinnedAlert = "KsCrewVehiclePinned";
    private static readonly LocId PinnedPopup = "ks-crew-vehicle-pinned-under";
    private static readonly LocId PinnedOthersPopup = "ks-crew-vehicle-pinned-others";
    private static readonly LocId WallExamineLine = "ks-crew-vehicle-pinned-wall-examine";
    private static readonly LocId ReleasedPopup = "ks-crew-vehicle-pin-released";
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

    /// <summary>
    ///     Whether <paramref name="mobUid"/> is pressed against something by <paramref name="hullUid"/>.
    /// </summary>
    public bool IsWallPinnedBy(EntityUid mobUid, EntityUid hullUid)
    {
        return _pinnedQuery.TryComp(mobUid, out var pinned) &&
               pinned.LifeStage <= ComponentLifeStage.Running &&
               pinned.WallHulls.Contains(hullUid);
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

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Pin and release are the server's, as for run-over's release.
        if (_netManager.IsClient)
            return;

        var now = _gameTiming.CurTime;
        PinUnderRestingHulls(now);
        UpdatePinned(now);
    }

    private void PinUnderRestingHulls(TimeSpan now)
    {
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
    }

    private void UpdatePinned(TimeSpan now)
    {
        _released.Clear();
        var pinnedQuery = EntityQueryEnumerator<KsCrewVehiclePinnedComponent, TransformComponent>();
        while (pinnedQuery.MoveNext(out var mobUid, out var pinnedComponent, out var mobTransform))
        {
            if (pinnedComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            Entity<KsCrewVehiclePinnedComponent> mob = (mobUid, pinnedComponent);
            var changed = ReleaseFromUnder(mob, mobTransform);
            changed |= _wallPinSystem.ReleaseFromWall(mob, mobTransform);
            if (pinnedComponent.UnderHulls.Count + pinnedComponent.WallHulls.Count == 0 || !CanStillBePinned(mobUid))
            {
                _released.Add(mobUid);
                continue;
            }

            if (changed)
                Dirty(mob);

            _wallPinSystem.UpdateDamage(mob, now);
        }

        // Removed after the enumeration.
        foreach (var mobUid in _released)
        {
            RemComp<KsCrewVehiclePinnedComponent>(mobUid);
        }

        _released.Clear();
    }

    /// <summary>
    ///     Lets go of <paramref name="mob"/> every hull that no longer has them under it.
    /// </summary>
    /// <returns>Whether any did.</returns>
    private bool ReleaseFromUnder(Entity<KsCrewVehiclePinnedComponent> mob, TransformComponent mobTransform)
    {
        _releasedHulls.Clear();
        foreach (var hullUid in mob.Comp.UnderHulls)
        {
            if (ShouldRelease(mob, mobTransform, hullUid))
                _releasedHulls.Add(hullUid);
        }

        foreach (var hullUid in _releasedHulls)
        {
            // Its pose is forgotten with it.
            mob.Comp.UnderHulls.Remove(hullUid);
            mob.Comp.Poses.Remove(hullUid);
        }

        return _releasedHulls.Count > 0;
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
                _pinEscapeSystem.HasEscapedFromUnder(mobUid, hull.Owner) ||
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

        AnnouncePinned(mobUid, hull.Owner, PinnedPopup);
    }

    /// <summary>
    ///     Tells <paramref name="mobUid"/>, with <paramref name="message"/>, and whoever sees it that a hull has just
    ///         pinned them.
    /// </summary>
    public void AnnouncePinned(EntityUid mobUid, EntityUid hullUid, LocId message)
    {
        _popupSystem.PopupEntity(KsPopupMessage.Create(message, ("vehicle", hullUid)),
            KsPopupMessage.Create(PinnedOthersPopup, ("vehicle", hullUid), ("victim", mobUid)),
            mobUid, mobUid, PopupType.MediumCaution);
    }

    private bool CanBePinned(EntityUid mobUid)
    {
        return CanStillBePinned(mobUid) && _standingSystem.IsDown(mobUid);
    }

    /// <summary>
    ///     Alive and not critical, not riding, not buckled. A pin doesn't need them to stay down: it stops them standing.
    /// </summary>
    public bool CanStillBePinned(EntityUid mobUid)
    {
        return !TerminatingOrDeleted(mobUid) &&
               _mobStateSystem.IsAlive(mobUid) &&
               !_riderQuery.HasComp(mobUid) &&
               !(_buckleQuery.TryComp(mobUid, out var buckle) && buckle.Buckled);
    }

    private bool ShouldRelease(Entity<KsCrewVehiclePinnedComponent> mob, TransformComponent mobTransform, EntityUid hullUid)
    {
        if (TerminatingOrDeleted(hullUid) ||
            !_pinQuery.TryComp(hullUid, out var pinComponent) ||
            Transform(hullUid).MapUid != mobTransform.MapUid)
        {
            return true;
        }

        if (mob.Comp.Poses.TryGetValue(hullUid, out var pose) && HasMovedFrom(pose, Transform(hullUid), pinComponent))
            return true;

        // Out from under it: dragged, thrown, teleported.
        return !IsUnderFootprint(mob, mobTransform, hullUid);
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
    ///     Whether <paramref name="mobUid"/> is under <paramref name="hullUid"/>, wherever it is now.
    /// </summary>
    public bool IsUnderFootprint(EntityUid mobUid, TransformComponent mobTransform, EntityUid hullUid)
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
