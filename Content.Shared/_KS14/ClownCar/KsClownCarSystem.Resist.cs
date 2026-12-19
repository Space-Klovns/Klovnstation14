using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Resist;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Popups;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    private readonly List<EntityUid> _heldResistCandidates = new();

    [SubscribeLocalEvent]
    private void OnResistAttempt(Entity<KsClownCarOccupantComponent> passenger, ref KsResistAttemptEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (TryComp<KsClownCarComponent>(passenger.Comp.Car, out var car))
            TryResist((passenger.Comp.Car, car), passenger.Owner);
    }

    [SubscribeLocalEvent]
    private void OnMoveInput(Entity<KsClownCarOccupantComponent> passenger, ref MoveInputEvent args)
    {
        // Applying a server state can raise MoveInputEvent for a stale held key during the state reset; reacting to it
        //      would run a predicted resist attempt on top of the state being applied.
        if (_gameTiming.ApplyingState || !args.HasDirectionalMovement)
            return;

        if (TryComp<KsClownCarComponent>(passenger.Comp.Car, out var car))
            TryResist((passenger.Comp.Car, car), passenger.Owner);
    }

    private void UpdateHeldResist()
    {
        // Collected first: a successful resist ejects everyone, removing the very components being enumerated.
        _heldResistCandidates.Clear();
        var query = EntityQueryEnumerator<KsClownCarOccupantComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out _, out var mover))
        {
            if (mover.HasDirectionalMovement)
                _heldResistCandidates.Add(uid);
        }

        foreach (var uid in _heldResistCandidates)
        {
            if (!TryComp<KsClownCarOccupantComponent>(uid, out var occupant))
                continue;

            if (TryComp<KsClownCarComponent>(occupant.Car, out var car))
                TryResist((occupant.Car, car), uid);
        }
    }

    /// <summary>
    ///     A passenger resisting (by button, WASD press, or holding a direction): feedback and progress on a
    ///         cooldown, predicted on both sides. The driver does not resist.
    /// </summary>
    public bool TryResist(Entity<KsClownCarComponent> car, EntityUid passenger)
    {
        if (!TryComp<KsClownCarOccupantComponent>(passenger, out var occupant) || occupant.Car != car.Owner)
            return false;
        if (car.Comp.Driver == passenger)
            return false;
        if (_gameTiming.CurTime < occupant.NextResist)
            return false;

        occupant.NextResist = _gameTiming.CurTime + car.Comp.ResistCooldown;
        DirtyField(passenger, occupant, nameof(KsClownCarOccupantComponent.NextResist));

        _audioSystem.PlayPredicted(car.Comp.ResistSound, car.Owner, user: passenger);
        _jitteringSystem.DoJitter(car.Owner, car.Comp.ResistTwitchTime, refresh: true,
            amplitude: car.Comp.ResistTwitchAmplitude,
            frequency: car.Comp.ResistTwitchFrequency);
        if (_gameTiming.IsFirstTimePredicted)
            _popupSystem.PopupEntity(KsPopupMessage.Create(ResistPopup), car.Owner, passenger);

        AddResistProgress(car);
        return true;
    }

    private void AddResistProgress(Entity<KsClownCarComponent> car)
    {
        var elapsed = (float)(_gameTiming.CurTime - car.Comp.ResistLastUpdated).TotalSeconds;
        car.Comp.ResistProgress = MathF.Max(0f, car.Comp.ResistProgress - car.Comp.ResistDecayPerSecond * elapsed);
        car.Comp.ResistLastUpdated = _gameTiming.CurTime;
        car.Comp.ResistProgress += car.Comp.ResistAmount;
        DirtyFields(car.Owner, car.Comp, null,
            nameof(KsClownCarComponent.ResistProgress),
            nameof(KsClownCarComponent.ResistLastUpdated));

        if (car.Comp.ResistProgress >= car.Comp.ResistThreshold)
            EjectAll(car);
    }
}
