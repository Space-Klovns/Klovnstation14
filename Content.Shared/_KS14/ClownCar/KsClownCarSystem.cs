using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared._KS14.Carrying;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.Examine;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Buckle;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.ClownCar;

/// <summary>
///     A single-entity car that swallows clowns: drag yourself onto it to get in, the first one in drives, and only
///         the driver leaves with the action. A crash or a successful passenger resist throws everyone out stunned.
/// </summary>
/// <remarks>
///     Everything here is shared and predicted. Physics callbacks only queue insertions and ejections, drained in
///         <see cref="Update"/> through scratch lists, because reparenting inside them is unsafe.
/// </remarks>
public sealed partial class KsClownCarSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private ActionContainerSystem _actionContainerSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private KsSharedContinuousSoundSystem _continuousSoundSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private KsFiremanCarrySystem _firemanCarrySystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private KsCrewVehicleRunOverSystem _runOverSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private VehicleSystem _vehicleSystem = default!;

    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<VehicleComponent> _vehicleQuery = default!;

    private static readonly LocId EnterPopup = "ks-clown-car-enter";
    private static readonly LocId FullPopup = "ks-clown-car-full";
    private static readonly LocId EjectedPopup = "ks-clown-car-ejected";
    private static readonly LocId ResistPopup = "ks-clown-car-resist";
    private static readonly LocId ExamineLine = "ks-clown-car-examine";
    private static readonly LocId NotFunnyPopup = "ks-clown-car-not-funny";
    private static readonly LocId NoPeelsPopup = "ks-clown-car-no-peels";
    private static readonly LocId PeelLoadedPopup = "ks-clown-car-peel-loaded";
    private static readonly LocId PulledDriverPopup = "ks-clown-car-pulled-driver";
    private static readonly LocId EjectedAllPopup = "ks-clown-car-ejected-all";
    private static readonly LocId NothingInsidePopup = "ks-clown-car-nothing-inside";
    private static readonly LocId HonkPopup = "ks-clown-car-honk-popup";

    private readonly List<(EntityUid Car, EntityUid Mob)> _pendingInserts = new();
    private readonly List<EntityUid> _pendingEjects = new();

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsClownCarComponent> car, ref ComponentStartup args)
    {
        _containerSystem.EnsureContainer<Container>(car.Owner, car.Comp.ContainerId);
        _containerSystem.EnsureContainer<Container>(car.Owner, car.Comp.PeelContainerId);
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsClownCarComponent> car, ref MapInitEvent args)
    {
        _containerSystem.EnsureContainer<Container>(car.Owner, car.Comp.ContainerId);
        _containerSystem.EnsureContainer<Container>(car.Owner, car.Comp.PeelContainerId);
        _actionContainerSystem.EnsureAction(car.Owner, ref car.Comp.ExitActionEntity, car.Comp.ExitAction);
        _actionContainerSystem.EnsureAction(car.Owner, ref car.Comp.DropPeelActionEntity, car.Comp.DropPeelAction);
        Dirty(car);
        UpdateEngineSound(car);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsClownCarComponent> car, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using (args.PushKsGroup(nameof(KsClownCarComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString(ExamineLine,
                ("count", car.Comp.Occupants.Count),
                ("capacity", car.Comp.Capacity)));
        }
    }

    [SubscribeLocalEvent]
    private void OnOperatorSet(Entity<KsClownCarComponent> car, ref VehicleOperatorSetEvent args)
    {
        // A predicting client may not have been sent the actions yet; the server's state brings them.
        if (TerminatingOrDeleted(car.Owner))
            return;

        if (_actionsSystem.GetAction(car.Comp.ExitActionEntity, logError: false) is { } exitAction)
            KsCrewVehicleDriverActions.Hand(_actionsSystem, car.Owner, exitAction, args);
        if (_actionsSystem.GetAction(car.Comp.DropPeelActionEntity, logError: false) is { } dropPeelAction)
            KsCrewVehicleDriverActions.Hand(_actionsSystem, car.Owner, dropPeelAction, args);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        DrainInserts();
        DrainEjects();
        UpdateHeldResist();
        UpdateUnderHullRelease();
        UpdateSleepingMobSmush();
        UpdateRevEngine();
        UpdateMoveWobble();
    }

    private void DrainInserts()
    {
        if (_pendingInserts.Count == 0)
            return;

        var inserts = new List<(EntityUid Car, EntityUid Mob)>(_pendingInserts);
        _pendingInserts.Clear();
        foreach (var (carUid, mob) in inserts)
        {
            if (!TerminatingOrDeleted(carUid) && !TerminatingOrDeleted(mob) &&
                TryComp<KsClownCarComponent>(carUid, out var car))
            {
                ForceInsert((carUid, car), mob);
            }
        }
    }

    private void DrainEjects()
    {
        if (_pendingEjects.Count == 0)
            return;

        var ejects = new List<EntityUid>(_pendingEjects);
        _pendingEjects.Clear();
        foreach (var carUid in ejects)
        {
            if (!TerminatingOrDeleted(carUid) && TryComp<KsClownCarComponent>(carUid, out var car))
                EjectAll((carUid, car));
        }
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is currently inside <paramref name="car"/>.
    /// </summary>
    public bool IsOccupant(Entity<KsClownCarComponent> car, EntityUid uid)
    {
        return TryComp<KsClownCarOccupantComponent>(uid, out var occupant) &&
               occupant.LifeStage <= ComponentLifeStage.Running &&
               occupant.Car == car.Owner;
    }

    /// <summary>
    ///     Puts <paramref name="entrant"/> into <paramref name="car"/>'s container, making them its driver if
    ///         <paramref name="canDrive"/> and it has none (and they are wearing enough clown attire to drive). Whoever
    ///         they carry comes along as a passenger, if there is room.
    /// </summary>
    private bool InsertOccupant(Entity<KsClownCarComponent> car, EntityUid entrant, bool canDrive)
    {
        var becomesDriver = canDrive && car.Comp.Driver == null;
        if (becomesDriver && !HasClownAttire(car, entrant))
            return false;

        // Put down beside the car first: a carry that ends once its carrier is inside puts the carried into the same
        //      container, as nobody's occupant and with no way out.
        EntityUid? carriedUid = null;
        if (TryComp<KsCarryingComponent>(entrant, out var carryingComponent))
        {
            carriedUid = carryingComponent.Carried;
            _firemanCarrySystem.StopCarrying(carriedUid.Value);
        }

        var container = _containerSystem.EnsureContainer<Container>(car.Owner, car.Comp.ContainerId);
        if (!_containerSystem.Insert(entrant, container))
            return false;

        var isDriver = false;
        if (becomesDriver &&
            _vehicleQuery.TryComp(car.Owner, out var vehicle) &&
            _vehicleSystem.TrySetOperator((car.Owner, vehicle), entrant))
        {
            car.Comp.Driver = entrant;
            isDriver = true;
        }

        car.Comp.Occupants.Add(entrant);

        var occupant = EnsureComp<KsClownCarOccupantComponent>(entrant);
        occupant.Car = car.Owner;
        occupant.IsDriver = isDriver;
        Dirty(entrant, occupant);

        _physicsSystem.SetCanCollide(entrant, false);
        _actionBlockerSystem.UpdateCanMove(entrant);

        Dirty(car);
        UpdateEngineSound(car);

        if (carriedUid != null)
            ForceInsert(car, carriedUid.Value, user: entrant);

        return true;
    }

    private void UpdateEngineSound(Entity<KsClownCarComponent> car)
    {
        _continuousSoundSystem.SetActive(car.Owner, car.Comp.EngineSound, car.Comp.Driver != null);
    }
}
