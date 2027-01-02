using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.ZLevel.Elevators;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Timing;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.ZLevel.Elevators;

/// <summary>
///     The buttons on the landings that call an elevator to them.
/// </summary>
public sealed partial class ZLevelElevatorCallButtonSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private UseDelaySystem _useDelaySystem = default!;
    [Dependency] private ZLevelElevatorSystem _elevatorSystem = default!;

    [SubscribeLocalEvent]
    private void OnCallButtonActivate(Entity<ZLevelElevatorCallButtonComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = TryPressCallButton(entity, args.User);
    }

    private bool TryPressCallButton(Entity<ZLevelElevatorCallButtonComponent> entity, EntityUid user)
    {
        if (_useDelaySystem.IsDelayed(entity.Owner))
            return false;

        _audioSystem.PlayPvs(entity.Comp.ClickSound, entity.Owner);

        if (!_elevatorSystem.TryGetElevatorZLevel(entity.Owner, out var zLevelEntity))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("zlevel-elevator-call-no-shaft"), entity.Owner, user);
            return true;
        }

        if (!_elevatorSystem.TryResolveElevator(entity.Owner, entity.Comp.ShaftId, out var elevatorEntity))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("zlevel-elevator-call-no-shaft"), entity.Owner, user);
            return true;
        }

        // Already here and not going anywhere, so there is nothing to call. Said out loud rather than
        //      silently ignored, because a button that does nothing reads as a broken one.
        // Travelling rather than merely active, so that a lift sitting out its dwell at this very floor
        //      counts as here. Treating a dwell as "still on its way" made the button queue a call the
        //      elevator would serve by dwelling at the same floor all over again, which to the person
        //      pressing it looks like the lift refusing to open.
        if (!entity.Comp.CallWhenPresent &&
            !_elevatorSystem.IsTravelling(elevatorEntity.Value.Owner) &&
            _elevatorSystem.TryGetElevatorZLevel(elevatorEntity.Value.Owner, out var elevatorZLevelEntity) &&
            elevatorZLevelEntity.Value.Owner == zLevelEntity.Value.Owner)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("zlevel-elevator-call-already-here"), entity.Owner, user);
            _useDelaySystem.TryResetDelay(entity.Owner);
            return true;
        }

        _useDelaySystem.TryResetDelay(entity.Owner);

        if (!_elevatorSystem.TryCallToZLevel(elevatorEntity.Value, zLevelEntity.Value.Owner))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("zlevel-elevator-call-no-shaft"), entity.Owner, user);
            return true;
        }

        _popupSystem.PopupEntity(KsPopupMessage.Create("zlevel-elevator-call-called"), entity.Owner, user);
        return true;
    }
}
