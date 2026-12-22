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
///         refuses to close while the holder stays next to it with the tool in hand.
/// </summary>
public sealed partial class KsDoorHoldOpenSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private PryingSystem _prying = default!;
    [Dependency] private SharedDoorSystem _door = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    private readonly List<EntityUid> _toRelease = new();

    /// <summary>
    ///     Adds the hold-open verbs to a door. Called by <see cref="PryingSystem"/>, which owns the door's alternative verbs.
    /// </summary>
    public void AddVerbs(Entity<DoorComponent> ent, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || args.Using is not { } tool)
            return;

        if (!TryComp<PryingComponent>(tool, out var prying) || !prying.Enabled || !prying.KsCanHoldDoors)
            return;

        var user = args.User;
        if (TryComp<KsDoorHeldOpenComponent>(ent, out var held))
        {
            if (held.Holder != user)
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
                        _prying.TryPry(ent, user, out _, tool, ksHoldOpen: true);
                        break;
                    case DoorState.Open or DoorState.Opening:
                        StartHolding(ent, user, tool);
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

    /// <summary>
    ///     Start holding an open door with <paramref name="tool"/>.
    /// </summary>
    public void StartHolding(EntityUid door, EntityUid user, EntityUid tool)
    {
        if (HasComp<KsDoorHeldOpenComponent>(door))
            return;

        var held = AddComp<KsDoorHeldOpenComponent>(door);
        held.Holder = user;
        held.Tool = tool;
        Dirty(door, held);

        _popup.PopupEntity(KsPopupMessage.Create("ks-door-hold-open-start", ("door", door)),
            KsPopupMessage.Create("ks-door-hold-open-start-others", ("user", user), ("door", door)),
            door,
            user);
    }

    /// <summary>
    ///     Let go of a held door. A firelock holding back a hazard shuts again.
    /// </summary>
    public void Release(Entity<KsDoorHeldOpenComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, logMissing: false))
            return;

        var holder = ent.Comp.Holder;
        RemComp<KsDoorHeldOpenComponent>(ent);

        if (Exists(holder))
            _popup.PopupEntity(KsPopupMessage.Create("ks-door-hold-open-release", ("door", ent.Owner)), ent, holder);

        if (TryComp<FirelockComponent>(ent, out var firelock) && firelock.IsLocked)
            _door.TryClose(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Letting go is decided by the server alone; the removed component reaches clients with the next state.
        if (!_net.IsServer)
            return;

        var query = EntityQueryEnumerator<KsDoorHeldOpenComponent, DoorComponent>();
        while (query.MoveNext(out var uid, out var held, out var door))
        {
            if (!StillHolding((uid, held, door)))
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
        var (doorUid, held, door) = ent;
        if (door.State is not (DoorState.Open or DoorState.Opening))
            return false;

        if (TerminatingOrDeleted(held.Holder) || TerminatingOrDeleted(held.Tool))
            return false;

        if (!_hands.IsHolding(held.Holder, held.Tool))
            return false;

        if (!_actionBlocker.CanInteract(held.Holder, doorUid) || _standing.IsDown(held.Holder))
            return false;

        return _interaction.InRangeUnobstructed(held.Holder, doorUid);
    }
}
