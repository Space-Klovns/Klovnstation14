using System.Numerics;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mobs;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    [SubscribeLocalEvent]
    private void OnCrashed(Entity<KsClownCarComponent> car, ref KsCrewVehicleCrashedEvent args)
    {
        _audioSystem.PlayPredicted(car.Comp.CrashSound, car.Owner, car.Comp.Driver);
        _audioSystem.PlayPredicted(car.Comp.CrashPinsSound, car.Owner, car.Comp.Driver);
        _audioSystem.PlayPredicted(car.Comp.HitHeavySound, car.Owner, car.Comp.Driver);
        _audioSystem.PlayPredicted(car.Comp.ShatterSound, car.Owner, car.Comp.Driver);
        _pendingEjects.Add(car.Owner);
    }

    // Occupants are transform children of the car and would be deleted before its components shut down; this is the
    //      one place the car being deleted can still put them out.
    [SubscribeLocalEvent]
    private void OnCarTerminating(Entity<KsClownCarComponent> car, ref EntityTerminatingEvent args)
    {
        // The whole map or grid is being deleted with the car: there is nowhere to put occupants, and everything is
        //      going with it anyway.
        var transform = Transform(car.Owner);
        if (!_mapSystem.MapExists(transform.MapID))
            return;
        if (transform.MapUid is not { } mapUid ||
            !TryComp(mapUid, out MetaDataComponent? mapMeta) ||
            mapMeta.EntityLifeStage >= EntityLifeStage.Terminating)
        {
            return;
        }

        if (transform.GridUid is { } gridUid &&
            (!TryComp(gridUid, out MetaDataComponent? gridMeta) ||
             gridMeta.EntityLifeStage >= EntityLifeStage.Terminating))
        {
            return;
        }

        EjectAll(car, stun: false);
    }

    [SubscribeLocalEvent]
    private void OnCarShutdown(Entity<KsClownCarComponent> car, ref ComponentShutdown args)
    {
        if (_gameTiming.ApplyingState || TerminatingOrDeleted(car.Owner))
            return;

        EjectAll(car, stun: false);
    }

    [SubscribeLocalEvent]
    private void OnOccupantShutdown(Entity<KsClownCarOccupantComponent> occupant, ref ComponentShutdown args)
    {
        // A removal arriving from the server brings the car's own state with it.
        if (_gameTiming.ApplyingState ||
            !TryComp<KsClownCarComponent>(occupant.Comp.Car, out var carComponent))
        {
            return;
        }

        var car = new Entity<KsClownCarComponent>(occupant.Comp.Car, carComponent);
        if (!TerminatingOrDeleted(car.Owner))
            RemoveOccupantFromContainerOnShutdown(car, occupant.Owner);

        RemoveOccupantBookkeeping(car, occupant.Owner);
    }

    [SubscribeLocalEvent]
    private void OnCarContainerRemoved(Entity<KsClownCarComponent> car, ref EntRemovedFromContainerMessage args)
    {
        if (_gameTiming.ApplyingState ||
            args.Container.ID != car.Comp.ContainerId ||
            _detachingOccupants.Contains(args.Entity) ||
            TerminatingOrDeleted(car.Owner))
        {
            return;
        }

        var uid = args.Entity;
        if (TryComp<KsClownCarOccupantComponent>(uid, out var occupant) &&
            occupant.Car == car.Owner &&
            occupant.LifeStage <= ComponentLifeStage.Running &&
            !TerminatingOrDeleted(uid))
        {
            // Removed from the container by something other than us: let them out.
            if (Transform(uid).ParentUid == car.Owner)
                _transformSystem.AttachToGridOrMap(uid);

            _physicsSystem.SetCanCollide(uid, true);
            RemComp(uid, occupant);
            _actionBlockerSystem.UpdateCanMove(uid);
        }

        RemoveOccupantBookkeeping(car, uid);
    }

    // A by-value event: the engine has Entity<T> handlers only for ref events.
    [SubscribeLocalEvent]
    private void OnOccupantMobStateChanged(EntityUid uid, KsClownCarOccupantComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || _gameTiming.ApplyingState)
            return;

        if (TryComp<KsClownCarComponent>(component.Car, out var car))
            Eject((component.Car, car), uid);
    }

    // A by-value class event: the engine has Entity<T> handlers only for ref events.
    [SubscribeLocalEvent]
    private void OnExitAction(EntityUid uid, KsClownCarComponent component, KsClownCarExitActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (TerminatingOrDeleted(uid) || component.Driver != args.Performer)
            return;

        CompleteExit((uid, component), args.Performer);
    }

    /// <summary>
    ///     Lets the driver out through the exit action, without a stun. Passengers stay driverless.
    /// </summary>
    public void CompleteExit(Entity<KsClownCarComponent> car, EntityUid entrant)
    {
        if (!TryComp<KsClownCarOccupantComponent>(entrant, out var occupant) ||
            occupant.Car != car.Owner ||
            car.Comp.Driver != entrant)
        {
            return;
        }

        DetachOccupant(car, entrant, GetEjectPositions(car, 1)[0]);
        _audioSystem.PlayPredicted(car.Comp.ExitSound, car.Owner, entrant);
    }

    /// <summary>
    ///     Ejects one occupant deterministically beside the car, without a stun.
    /// </summary>
    public void Eject(Entity<KsClownCarComponent> car, EntityUid occupant)
    {
        if (TerminatingOrDeleted(car.Owner) || TerminatingOrDeleted(occupant))
            return;

        DetachOccupant(car, occupant, GetEjectPositions(car, 1)[0]);
    }

    /// <summary>
    ///     Stops the car and ejects everyone, the driver included: the one path for a crash, a successful resist and
    ///         the car being deleted (the last without a stun).
    /// </summary>
    public void EjectAll(Entity<KsClownCarComponent> car, bool stun = true)
    {
        var occupants = new List<EntityUid>(car.Comp.Occupants);
        var positions = GetEjectPositions(car, occupants.Count);
        for (var index = 0; index < occupants.Count; index++)
            EjectOne(car, occupants[index], positions[index], stun);

        StopCarAndClearDriver(car);
    }

    /// <summary>
    ///     Pulls only the driver out, knocking them down, leaving passengers inside.
    /// </summary>
    public void EjectDriver(Entity<KsClownCarComponent> car, TimeSpan knockdown)
    {
        if (TerminatingOrDeleted(car.Owner) || car.Comp.Driver is not { } driver || TerminatingOrDeleted(driver))
            return;

        DetachOccupant(car, driver, GetEjectPositions(car, 1)[0]);
        if (!TerminatingOrDeleted(driver))
            _stunSystem.TryKnockdown(driver, knockdown, refresh: true, force: true);
    }

    /// <summary>
    ///     Stops the car and ejects everyone, knocking down only the driver.
    /// </summary>
    public void EjectAllOutsider(Entity<KsClownCarComponent> car, TimeSpan driverKnockdown)
    {
        if (TerminatingOrDeleted(car.Owner))
            return;

        var driver = car.Comp.Driver;
        var occupants = new List<EntityUid>(car.Comp.Occupants);
        var positions = GetEjectPositions(car, occupants.Count);
        for (var index = 0; index < occupants.Count; index++)
        {
            var occupant = occupants[index];
            if (TerminatingOrDeleted(occupant))
                continue;

            DetachOccupant(car, occupant, positions[index]);
            if (occupant == driver)
                _stunSystem.TryKnockdown(occupant, driverKnockdown, refresh: true, force: true);
        }

        StopCarAndClearDriver(car);
    }

    private void EjectOne(Entity<KsClownCarComponent> car, EntityUid occupant, MapCoordinates target, bool stun)
    {
        if (TerminatingOrDeleted(occupant))
            return;

        DetachOccupant(car, occupant, target);

        if (!stun)
            return;

        // Knockdown first: for a non-crawler it falls back to paralyze for CrashKnockdown, which the stun call then
        //      extends to CrashStun; a crawler gets its own CrashKnockdown timer plus the pure CrashStun.
        _stunSystem.TryKnockdown(occupant, car.Comp.CrashKnockdown, refresh: true, force: true);
        _stunSystem.TryUpdateStunDuration(occupant, car.Comp.CrashStun);
        if (_gameTiming.IsFirstTimePredicted)
            _popupSystem.PopupEntity(KsPopupMessage.Create(EjectedPopup), occupant, occupant);
    }

    private void StopCarAndClearDriver(Entity<KsClownCarComponent> car)
    {
        var remainingDriver = car.Comp.Driver;
        car.Comp.Driver = null;
        if (TerminatingOrDeleted(car.Owner))
            return;

        _physicsSystem.SetLinearVelocity(car.Owner, Vector2.Zero);
        if (remainingDriver == null)
            return;

        // Fallback for a driver bookkeeping did not clear (for example one with no occupant component).
        if (_vehicleQuery.TryComp(car.Owner, out var vehicle))
            _vehicleSystem.TryRemoveOperator((car.Owner, vehicle));
        Dirty(car);
        UpdateEngineSound(car);
    }

    private void DetachOccupant(Entity<KsClownCarComponent> car, EntityUid occupant, MapCoordinates target)
    {
        RemoveFromContainer(car, occupant, reparent: false);
        _transformSystem.SetMapCoordinates(occupant, target);
        _physicsSystem.SetCanCollide(occupant, true);
        _physicsSystem.SetLinearVelocity(occupant, Vector2.Zero);
        RemComp<KsClownCarOccupantComponent>(occupant);
        _actionBlockerSystem.UpdateCanMove(occupant);
    }

    private void RemoveOccupantFromContainerOnShutdown(Entity<KsClownCarComponent> car, EntityUid uid)
    {
        var terminating = TerminatingOrDeleted(uid);
        if (!RemoveFromContainer(car, uid, reparent: !terminating) || terminating)
            return;

        _physicsSystem.SetCanCollide(uid, true);
        _actionBlockerSystem.UpdateCanMove(uid);
    }

    private bool RemoveFromContainer(Entity<KsClownCarComponent> car, EntityUid uid, bool reparent)
    {
        if (!_containerSystem.TryGetContainer(car.Owner, car.Comp.ContainerId, out var container) ||
            !container.Contains(uid))
        {
            return false;
        }

        _detachingOccupants.Add(uid);
        try
        {
            return _containerSystem.Remove((uid, null, null), container, reparent: reparent, force: true);
        }
        finally
        {
            _detachingOccupants.Remove(uid);
        }
    }

    private void RemoveOccupantBookkeeping(Entity<KsClownCarComponent> car, EntityUid uid)
    {
        var changed = car.Comp.Occupants.Remove(uid);
        var carAlive = !TerminatingOrDeleted(car.Owner) && car.Comp.LifeStage <= ComponentLifeStage.Running;
        if (car.Comp.Driver == uid)
        {
            car.Comp.Driver = null;
            changed = true;
            // A deleted driver is already cleared by VehicleSystem.OnOperatorShutdown; a living one still holds
            //      the operator component.
            if (carAlive && !TerminatingOrDeleted(uid) &&
                _vehicleQuery.TryComp(car.Owner, out var vehicle))
            {
                _vehicleSystem.TryRemoveOperator((car.Owner, vehicle));
            }

            if (carAlive)
                UpdateEngineSound(car);
        }

        // Nobody is left to struggle: whoever is swallowed next has all of it ahead of them.
        if (changed && !car.Comp.Occupants.Exists(occupantUid => occupantUid != car.Comp.Driver))
            car.Comp.ResistProgress = 0f;

        if (changed && carAlive)
            Dirty(car);
    }
}
