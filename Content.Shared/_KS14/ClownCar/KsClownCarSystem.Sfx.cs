using Content.Shared._KS14.CrewVehicle.Horn;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Jittering;
using Content.Shared.Movement.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;

    // A by-value class event: the engine has Entity<T> handlers only for ref events.
    [SubscribeLocalEvent(before: [typeof(KsCrewVehicleHornSystem)])]
    private void OnCarHorn(EntityUid uid, KsClownCarComponent component, KsCrewVehicleHornActionEvent args)
    {
        if (args.Handled || component.Driver != args.Performer)
            return;

        if (_gameTiming.IsFirstTimePredicted)
            _popupSystem.PopupEntity(KsPopupMessage.Create(HonkPopup), uid);
    }

    private void UpdateMoveWobble()
    {
        // Only the server and the first prediction tick drive the wobble.
        if (!_gameTiming.IsFirstTimePredicted)
            return;

        var query = EntityQueryEnumerator<KsClownCarComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var car, out var mover))
        {
            if (car.Driver is not { } driver || !mover.HasDirectionalMovement)
                continue;
            if (_netManager.IsClient && _playerManager.LocalEntity != driver)
                continue;

            // Do not replace a stronger resist twitch with the small driving wobble.
            if (TryComp<JitteringComponent>(uid, out var jitter) &&
                (jitter.Amplitude > car.MoveWobbleAmplitude || jitter.Frequency > car.MoveWobbleFrequency))
            {
                continue;
            }

            _jitteringSystem.DoJitter(uid, car.MoveWobbleTime, refresh: true,
                amplitude: car.MoveWobbleAmplitude,
                frequency: car.MoveWobbleFrequency);
        }
    }

    private void UpdateRevEngine()
    {
        // Only the server and the first prediction tick drive the throttle and sound.
        if (!_gameTiming.IsFirstTimePredicted)
            return;

        var query = EntityQueryEnumerator<KsClownCarComponent, InputMoverComponent>();
        while (query.MoveNext(out var uid, out var car, out var mover))
        {
            if (car.Driver is not { } driver || !mover.HasDirectionalMovement)
                continue;
            if (_netManager.IsClient && _playerManager.LocalEntity != driver)
                continue;
            if (_gameTiming.CurTime < car.RevEngineNext)
                continue;

            car.RevEngineNext = _gameTiming.CurTime + car.RevEngineCooldown;
            _audioSystem.PlayPredicted(car.RevEngineSound, uid, driver);
        }
    }
}
