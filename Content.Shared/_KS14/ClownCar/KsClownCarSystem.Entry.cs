using Content.Shared._KS14.Carrying;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Squish;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Popups;
using Robust.Shared.Physics.Events;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    [Dependency] private KsSquishSystem _squishSystem = default!;

    private readonly HashSet<EntityUid> _detachingOccupants = new();

    [SubscribeLocalEvent]
    private void OnCanDropTarget(Entity<KsClownCarComponent> car, ref CanDropTargetEvent args)
    {
        if (args.Handled)
            return;

        // A full or unattired car still accepts the drop so TryStartEnter can show why; it refuses to enter there.
        args.CanDrop = CanEnterIgnoringCapacity(car, args.Dragged, args.User);
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnDragDropTarget(Entity<KsClownCarComponent> car, ref DragDropTargetEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = TryStartEnter(car, args.Dragged, args.User);
    }

    /// <summary>
    ///     Whether <paramref name="dragged"/> may enter <paramref name="car"/> by dragging themselves onto it:
    ///         self-entry only, only while there is room, and only with enough clown attire to drive a driverless car.
    /// </summary>
    public bool CanEnter(Entity<KsClownCarComponent> car, EntityUid dragged, EntityUid user)
    {
        return CanEnterIgnoringCapacity(car, dragged, user) &&
               HasRoom(car) &&
               !NeedsClownAttire(car, dragged);
    }

    private bool CanEnterIgnoringCapacity(Entity<KsClownCarComponent> car, EntityUid dragged, EntityUid user)
    {
        return dragged == user && CanHostMob(car, dragged);
    }

    private bool CanInsert(Entity<KsClownCarComponent> car, EntityUid mob)
    {
        return CanHostMob(car, mob) && HasRoom(car);
    }

    private bool CanHostMob(Entity<KsClownCarComponent> car, EntityUid mob)
    {
        if (!_mobStateQuery.HasComp(mob) || IsOccupant(car, mob))
            return false;
        if (_buckleSystem.IsBuckled(mob) || _containerSystem.IsEntityInContainer(mob))
            return false;

        return true;
    }

    private bool HasRoom(Entity<KsClownCarComponent> car)
    {
        return car.Comp.Occupants.Count < car.Comp.Capacity;
    }

    /// <summary>
    ///     Starts <paramref name="dragged"/> climbing into <paramref name="car"/> themselves.
    /// </summary>
    public bool TryStartEnter(Entity<KsClownCarComponent> car, EntityUid dragged, EntityUid user)
    {
        if (!CanEnter(car, dragged, user))
        {
            if (CanEnterIgnoringCapacity(car, dragged, user))
            {
                if (!HasRoom(car))
                {
                    _popupSystem.PopupEntity(
                        KsPopupMessage.Create(FullPopup),
                        car.Owner,
                        user,
                        PopupType.MediumCaution);
                }
                else if (NeedsClownAttire(car, dragged))
                {
                    _popupSystem.PopupEntity(
                        KsPopupMessage.Create(NotFunnyPopup),
                        car.Owner,
                        user,
                        PopupType.MediumCaution);
                }
            }

            return false;
        }

        var doAfter = new DoAfterArgs(EntityManager, user, car.Comp.EntryDelay, new KsClownCarEnterDoAfterEvent(), car)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = false,
        };

        return _doAfterSystem.TryStartDoAfter(doAfter);
    }

    [SubscribeLocalEvent]
    private void OnEnterDoAfter(Entity<KsClownCarComponent> car, ref KsClownCarEnterDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;
        if (CanEnter(car, args.User, args.User))
            CompleteEnter(car, args.User);
    }

    private void CompleteEnter(Entity<KsClownCarComponent> car, EntityUid entrant)
    {
        if (InsertOccupant(car, entrant, canDrive: true))
            PlayEnterFeedback(car, entrant, entrant, firstTimeOnly: false);
    }

    /// <summary>
    ///     Puts <paramref name="mob"/> inside <paramref name="car"/> without a do-after: a fireman-carried mob used on
    ///         it, or an already-down mob it was driven over.
    /// </summary>
    /// <param name="user">Whose action it is, if not the mob's own: their client predicts the sound.</param>
    public void ForceInsert(Entity<KsClownCarComponent> car, EntityUid mob, EntityUid? user = null)
    {
        if (TerminatingOrDeleted(mob) || !CanInsert(car, mob))
            return;

        if (!InsertOccupant(car, mob, canDrive: false))
            return;

        RemComp<KsCrewVehicleUnderHullComponent>(mob);
        PlayEnterFeedback(car, mob, user ?? mob, firstTimeOnly: true);
    }

    private void PlayEnterFeedback(Entity<KsClownCarComponent> car, EntityUid entrant, EntityUid user, bool firstTimeOnly)
    {
        if (firstTimeOnly && !_gameTiming.IsFirstTimePredicted)
            return;

        _audioSystem.PlayPredicted(car.Comp.EnterSound, car.Owner, user);
        if (_gameTiming.IsFirstTimePredicted)
            _popupSystem.PopupEntity(KsPopupMessage.Create(EnterPopup), car.Owner, entrant);
    }

    [SubscribeLocalEvent]
    private void OnCarriedMobUsedOnTarget(Entity<KsClownCarComponent> car, ref KsCarriedMobUsedOnTargetEvent args)
    {
        if (args.Handled || !CanInsert(car, args.Carried))
            return;

        _firemanCarrySystem.StopCarrying(args.Carried);
        ForceInsert(car, args.Carried, user: args.User);
        args.Handled = true;
    }

    // Before run-over: a standing mob is kidnapped before run-over's knockdown marks it down, which would send it to
    //      the downed smush path instead. Only one handler applies the outcome.
    [SubscribeLocalEvent(before: [typeof(KsCrewVehicleRunOverSystem)])]
    private void OnStartCollideInsert(Entity<KsClownCarComponent> car, ref StartCollideEvent args)
    {
        if (_gameTiming.ApplyingState)
            return;

        if (!TryComp<KsCrewVehicleRunOverComponent>(car.Owner, out var runOver) ||
            args.OurFixtureId != runOver.Fixture)
        {
            return;
        }

        if (!args.OtherFixture.Hard || !_mobStateQuery.HasComp(args.OtherEntity))
            return;

        var mob = args.OtherEntity;
        if (_runOverSystem.IsStruck(mob) || _runOverSystem.IsUnder(mob, car.Owner) || IsOccupant(car, mob))
            return;

        // Only an actively driven car touches mobs at run-over speed, not one parked on top of them.
        if (_vehicleQuery.CompOrNull(car.Owner)?.Operator is not { } driver)
            return;

        if (_runOverSystem.ClosingSpeed(car.Owner, args.OurBody, mob) < runOver.MinSpeed)
            return;

        HandleRunOverHit(car, mob, driver);
    }

    /// <summary>
    ///     Applies the car's run-over outcome to <paramref name="mob"/>: kidnap a standing mob when the option is on,
    ///         otherwise smush a downed one; the old behavior knocks down standing mobs and swallows downed ones.
    /// </summary>
    private void HandleRunOverHit(Entity<KsClownCarComponent> car, EntityUid mob, EntityUid driver)
    {
        if (_gameTiming.IsFirstTimePredicted)
            _audioSystem.PlayPredicted(car.Comp.RamSound, car.Owner, driver);

        if (car.Comp.KidnapOnlyStanding)
        {
            if (!_standingStateSystem.IsDown(mob))
            {
                _stunSystem.TryUpdateParalyzeDuration(mob, car.Comp.KidnapStun);
                if (car.Comp.Occupants.Count < car.Comp.Capacity)
                    _pendingInserts.Add((car.Owner, mob));
                return;
            }

            _stunSystem.TryUpdateParalyzeDuration(mob, car.Comp.SmushStun);
            if (_gameTiming.IsFirstTimePredicted)
            {
                _squishSystem.TrySquish(mob, car.Comp.SmushDuration, horizontal: true, maxLevel: car.Comp.SmushMaxLevel);
                _audioSystem.PlayPredicted(car.Comp.SquishSound, car.Owner, driver);
            }
            return;
        }

        // Older behavior: standing mobs are handled by RunOver; only an already-down mob is swallowed.
        if (!_standingStateSystem.IsDown(mob) || car.Comp.Occupants.Count >= car.Comp.Capacity)
            return;

        if (_gameTiming.IsFirstTimePredicted)
            _audioSystem.PlayPredicted(car.Comp.HitHeavySound, car.Owner, driver);
        _pendingInserts.Add((car.Owner, mob));
    }

    [SubscribeLocalEvent]
    private void OnOccupantUpdateCanMove(Entity<KsClownCarOccupantComponent> occupant, ref UpdateCanMoveEvent args)
    {
        // The driver's keys are relayed to the car, so they must keep CanMove; passengers move nothing.
        if (HasComp<RelayInputMoverComponent>(occupant.Owner))
            return;

        args.Cancel();
    }
}
