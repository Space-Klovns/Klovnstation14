using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Damage.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     The other way a crew vehicle pins someone (<see cref="KsCrewVehiclePinSystem"/>): standing, pressed by a driven hull
///         against something that won't give. It hurts them for as long as it lasts, and ends when the hull backs off.
/// </summary>
/// <remarks>
///     The pinned person, and the sweep over them, are <see cref="KsCrewVehiclePinSystem"/>'s: a hull may hold one person
///         both ways.
/// </remarks>
public sealed partial class KsCrewVehicleWallPinSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private KsCrewVehiclePinEscapeSystem _pinEscapeSystem = default!;
    [Dependency] private KsCrewVehiclePinSystem _pinSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StandingStateSystem _standingSystem = default!;

    [Dependency] private EntityQuery<KsCrewVehiclePinComponent> _pinQuery = default!;
    [Dependency] private EntityQuery<VehicleComponent> _vehicleQuery = default!;

    private static readonly LocId PinnedWallPopup = "ks-crew-vehicle-pinned-wall";
    private static readonly LocId PinningPopup = "ks-crew-vehicle-pinning";

    /// <summary>
    ///     A driven hull presses a standing mob it is carrying against something that won't give (the carry controller
    ///         has stopped the hull). Pins it there until the hull backs off. Server only.
    /// </summary>
    public void NotifyWallContact(Entity<KsCrewVehiclePinComponent> hull, EntityUid mobUid)
    {
        if (_netManager.IsClient ||
            _pinSystem.IsWallPinnedBy(mobUid, hull.Owner) ||
            _standingSystem.IsDown(mobUid) ||
            !_pinSystem.CanStillBePinned(mobUid) ||
            _pinEscapeSystem.HasJustEscapedWall(mobUid))
        {
            return;
        }

        var wasPinned = _pinSystem.IsPinned(mobUid);
        var pinned = EnsureComp<KsCrewVehiclePinnedComponent>(mobUid);
        pinned.WallHulls.Add(hull.Owner);
        if (!wasPinned)
            pinned.NextDamage = _gameTiming.CurTime + hull.Comp.DamageInterval;

        Dirty(mobUid, pinned);
        if (wasPinned)
            return;

        _pinSystem.AnnouncePinned(mobUid, hull.Owner, PinnedWallPopup);
        if (_vehicleQuery.CompOrNull(hull.Owner)?.Operator is { } driverUid)
            _popupSystem.PopupEntity(KsPopupMessage.Create(PinningPopup, ("victim", mobUid)), driverUid, driverUid);
    }

    /// <summary>
    ///     Lets go of <paramref name="mob"/> every hull that no longer presses them.
    /// </summary>
    /// <returns>Whether any did.</returns>
    public bool ReleaseFromWall(Entity<KsCrewVehiclePinnedComponent> mob, TransformComponent mobTransform)
    {
        return mob.Comp.WallHulls.RemoveWhere(hullUid => ShouldRelease(mob.Owner, mobTransform, hullUid)) > 0;
    }

    private bool ShouldRelease(EntityUid mobUid, TransformComponent mobTransform, EntityUid hullUid)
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

    /// <summary>
    ///     Has the hulls pressing <paramref name="mob"/>, if any, hurt them when it is time to.
    /// </summary>
    public void UpdateDamage(Entity<KsCrewVehiclePinnedComponent> mob, TimeSpan now)
    {
        if (mob.Comp.WallHulls.Count == 0 || now < mob.Comp.NextDamage)
            return;

        var interval = TimeSpan.Zero;
        foreach (var hullUid in mob.Comp.WallHulls)
        {
            if (!_pinQuery.TryComp(hullUid, out var pinComponent))
                continue;

            interval = TimeSpan.FromTicks(Math.Max(interval.Ticks, pinComponent.DamageInterval.Ticks));
            if (pinComponent.WallDamage != null)
            {
                // Not an interruption: the pin hurting them mustn't keep them from escaping it.
                _damageableSystem.TryChangeDamage(mob.Owner, pinComponent.WallDamage, interruptsDoAfters: false,
                    origin: _vehicleQuery.CompOrNull(hullUid)?.Operator ?? hullUid);
            }
        }

        mob.Comp.NextDamage = now + interval;
    }
}
