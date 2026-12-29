using Content.Shared._KS14.Doors.Components;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Prying.Components;
using Content.Shared.Prying.Systems;
using Content.Shared.Standing;
using Content.Shared.Verbs;
using Robust.Shared.Network;

namespace Content.Shared._KS14.Doors;

/// <summary>
///     Lets a prying tool with <see cref="PryingComponent.KsCanHoldDoors"/> hold a door or firelock open: the door
///         refuses to close, or to be pried shut, while the holder stays next to it with the tool in hand.
/// </summary>
public sealed partial class KsDoorHoldOpenSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private PryingSystem _pryingSystem = default!;
    [Dependency] private SharedDoorSystem _doorSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;

    private readonly List<EntityUid> _toRelease = new();

    /// <summary>
    ///     Adds the hold-open verbs to a door. Called by <see cref="PryingSystem"/>, which owns the door's alternative verbs.
    /// </summary>
    public void AddVerbs(Entity<DoorComponent> ent, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || args.Using is not { } toolUid)
            return;

        if (!TryComp<PryingComponent>(toolUid, out var pryingComponent) || !pryingComponent.Enabled || !pryingComponent.KsCanHoldDoors)
            return;

        var userUid = args.User;
        if (TryComp<KsDoorHeldOpenComponent>(ent, out var heldComponent))
        {
            if (heldComponent.Holder != userUid)
                return;

            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("ks-door-hold-open-verb-release"),
                Act = () => Release(ent.Owner),
            });
            return;
        }

        if (ent.Comp.State is not (DoorState.Open or DoorState.Opening or DoorState.Closed))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("ks-door-hold-open-verb"),
            Act = () =>
            {
                // Read the state again: the door may have moved on since the verbs were listed.
                switch (ent.Comp.State)
                {
                    case DoorState.Closed:
                        _pryingSystem.TryPry(ent, userUid, out _, toolUid, ksHoldOpen: true);
                        break;
                    case DoorState.Open or DoorState.Opening:
                        StartHolding(ent, userUid, toolUid);
                        break;
                }
            },
        });
    }

    // A by-value class event, so no Entity<T> handler (RA0054).
    [SubscribeLocalEvent]
    private void OnBeforeClosed(EntityUid uid, KsDoorHeldOpenComponent component, BeforeDoorClosedEvent args)
    {
        args.Cancel();
    }

    // Prying shuts a door without asking BeforeDoorClosedEvent, so it is refused separately.
    [SubscribeLocalEvent]
    private void OnBeforePry(Entity<KsDoorHeldOpenComponent> entity, ref BeforePryEvent args)
    {
        args.Cancelled = true;
    }

    /// <summary>
    ///     Start holding an open or opening door with <paramref name="toolUid"/>. Does nothing to a door in any other state.
    /// </summary>
    public void StartHolding(EntityUid doorUid, EntityUid userUid, EntityUid toolUid)
    {
        if (!TryComp<DoorComponent>(doorUid, out var doorComponent) ||
            doorComponent.State is not (DoorState.Open or DoorState.Opening) ||
            HasComp<KsDoorHeldOpenComponent>(doorUid))
            return;

        var heldComponent = AddComp<KsDoorHeldOpenComponent>(doorUid);
        heldComponent.Holder = userUid;
        heldComponent.Tool = toolUid;
        Dirty(doorUid, heldComponent);

        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-door-hold-open-start", ("door", doorUid)),
            KsPopupMessage.Create("ks-door-hold-open-start-others", ("user", userUid), ("door", doorUid)),
            doorUid,
            userUid);
    }

    /// <summary>
    ///     Let go of a held door. A firelock holding back a hazard shuts again.
    /// </summary>
    /// <remarks>
    ///     A firelock only checks for hazards while shut, so it shuts here on what it saw before it was opened: a hazard
    ///         that began since then doesn't shut it (alarms still can), and one that has cleared since still does.
    /// </remarks>
    public void Release(Entity<KsDoorHeldOpenComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, logMissing: false))
            return;

        var holderUid = ent.Comp.Holder;
        RemComp<KsDoorHeldOpenComponent>(ent);

        if (Exists(holderUid))
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-door-hold-open-release", ("door", ent.Owner)), ent, holderUid);

        if (TryComp<FirelockComponent>(ent, out var firelockComponent) && firelockComponent.IsLocked)
            _doorSystem.TryClose(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Letting go is decided by the server alone; the removed component reaches clients with the next state.
        if (!_netManager.IsServer)
            return;

        var query = EntityQueryEnumerator<KsDoorHeldOpenComponent, DoorComponent>();
        while (query.MoveNext(out var uid, out var heldComponent, out var doorComponent))
        {
            if (!StillHolding((uid, heldComponent, doorComponent)))
                _toRelease.Add(uid);
        }

        foreach (var uid in _toRelease)
        {
            Release(uid);
        }
        _toRelease.Clear();
    }

    private bool StillHolding(Entity<KsDoorHeldOpenComponent, DoorComponent> ent)
    {
        var (doorUid, heldComponent, doorComponent) = ent;
        if (doorComponent.State is not (DoorState.Open or DoorState.Opening))
            return false;

        if (TerminatingOrDeleted(heldComponent.Holder) || TerminatingOrDeleted(heldComponent.Tool))
            return false;

        if (!_handsSystem.IsHolding(heldComponent.Holder, heldComponent.Tool))
            return false;

        if (!_actionBlockerSystem.CanInteract(heldComponent.Holder, doorUid) || _standingStateSystem.IsDown(heldComponent.Holder))
            return false;

        return _interactionSystem.InRangeUnobstructed(heldComponent.Holder, doorUid);
    }
}
