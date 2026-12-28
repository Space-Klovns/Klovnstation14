using Content.Shared._KS14.Carrying;
using Content.Shared._KS14.Grab;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Resist;
using Content.Shared.DoAfter;
using Content.Shared.Popups;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     Breaking free of the crew vehicles pinning you (<see cref="KsCrewVehiclePinSystem"/>), by resisting or by the alert,
///         and what that earns: those hulls don't pin you again until you are out from under them, or have had a moment to
///         step aside (<see cref="KsCrewVehiclePinEscapedComponent"/>).
/// </summary>
public sealed partial class KsCrewVehiclePinEscapeSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private KsCrewVehiclePinSystem _pinSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    [Dependency] private EntityQuery<KsCrewVehiclePinComponent> _pinQuery = default!;
    [Dependency] private EntityQuery<KsCrewVehiclePinEscapedComponent> _escapedQuery = default!;

    private static readonly LocId EscapingPopup = "ks-crew-vehicle-pin-escaping";
    private static readonly LocId EscapingWallPopup = "ks-crew-vehicle-pin-escaping-wall";
    private static readonly LocId EscapedPopup = "ks-crew-vehicle-pin-escaped";
    private static readonly LocId EscapedWallPopup = "ks-crew-vehicle-pin-escaped-wall";

    private readonly List<EntityUid> _forgotten = new();

    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(KsCrewVehiclePinSystem));
    }

    /// <summary>
    ///     Whether <paramref name="mobUid"/> has broken free of <paramref name="hullUid"/> and is still under it.
    /// </summary>
    public bool HasEscapedFromUnder(EntityUid mobUid, EntityUid hullUid)
    {
        return _escapedQuery.TryComp(mobUid, out var escaped) && escaped.Hulls.Contains(hullUid);
    }

    /// <summary>
    ///     Whether <paramref name="mobUid"/> broke free from against something a moment ago, and can't be pinned so yet.
    /// </summary>
    public bool HasJustEscapedWall(EntityUid mobUid)
    {
        return _escapedQuery.TryComp(mobUid, out var escaped) && _gameTiming.CurTime < escaped.WallUntil;
    }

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
        // A by-value class event: the engine has Entity<T> handlers only for ref events.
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

        // The longest of them: every hull has to be got out from under.
        var duration = TimeSpan.Zero;
        var breakDamage = 0f;
        AddHulls(mob.Comp.UnderHulls, againstWall: false, ref duration, ref breakDamage);
        AddHulls(mob.Comp.WallHulls, againstWall: true, ref duration, ref breakDamage);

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

    /// <summary>
    ///     Raises <paramref name="duration"/> and <paramref name="breakDamage"/> to the greatest any of
    ///         <paramref name="hulls"/> asks for.
    /// </summary>
    private void AddHulls(HashSet<EntityUid> hulls, bool againstWall, ref TimeSpan duration, ref float breakDamage)
    {
        foreach (var hullUid in hulls)
        {
            if (!_pinQuery.TryComp(hullUid, out var pinComponent))
                continue;

            var escapeTime = againstWall ? pinComponent.WallEscapeTime : pinComponent.UnderEscapeTime;
            duration = TimeSpan.FromTicks(Math.Max(duration.Ticks, escapeTime.Ticks));
            breakDamage = Math.Max(breakDamage, pinComponent.EscapeBreakDamage);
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

    /// <summary>
    ///     Forgets the escapes that are over: out from under every hull escaped, and past the moment to step aside.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_netManager.IsClient)
            return;

        var now = _gameTiming.CurTime;
        _forgotten.Clear();
        var escapedQuery = EntityQueryEnumerator<KsCrewVehiclePinEscapedComponent, TransformComponent>();
        while (escapedQuery.MoveNext(out var mobUid, out var escapedComponent, out var mobTransform))
        {
            escapedComponent.Hulls.RemoveWhere(hullUid => !_pinSystem.IsUnderFootprint(mobUid, mobTransform, hullUid));
            if (escapedComponent.Hulls.Count == 0 && now >= escapedComponent.WallUntil)
                _forgotten.Add(mobUid);
        }

        foreach (var mobUid in _forgotten)
        {
            RemComp<KsCrewVehiclePinEscapedComponent>(mobUid);
        }

        _forgotten.Clear();
    }
}
