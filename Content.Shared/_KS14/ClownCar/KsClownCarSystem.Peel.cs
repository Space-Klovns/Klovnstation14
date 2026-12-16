using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Slippery;
using Robust.Shared.Audio;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    [Dependency] private SharedHandsSystem _handsSystem = default!;

    private const float PeelClickVolume = -6f;

    /// <summary>
    ///     Whether <paramref name="uid"/> is a slippery thing the car can load into its hopper.
    /// </summary>
    private bool IsLoadablePeel(EntityUid uid)
    {
        return HasComp<SlipperyComponent>(uid);
    }

    // A by-value class event: the engine has Entity<T> handlers only for ref events.
    [SubscribeLocalEvent]
    private void OnInteractUsing(EntityUid uid, KsClownCarComponent component, InteractUsingEvent args)
    {
        if (args.Handled || !IsLoadablePeel(args.Used))
            return;

        if (!TryAddPeel((uid, component), args.Used, args.User))
            return;

        args.Handled = true;
    }

    // A by-value class event: the engine has Entity<T> handlers only for ref events.
    [SubscribeLocalEvent]
    private void OnDropPeelAction(EntityUid uid, KsClownCarComponent component, KsClownCarDropPeelActionEvent args)
    {
        if (args.Handled || component.Driver != args.Performer)
            return;

        args.Handled = true;
        if (!_containerSystem.TryGetContainer(uid, component.PeelContainerId, out var container) ||
            container.ContainedEntities.Count == 0)
        {
            if (_gameTiming.IsFirstTimePredicted)
                _popupSystem.PopupEntity(KsPopupMessage.Create(NoPeelsPopup), uid, args.Performer, PopupType.SmallCaution);
            return;
        }

        var peel = container.ContainedEntities[^1];
        if (!_containerSystem.Remove(peel, container, reparent: false, force: true))
            return;

        _audioSystem.PlayPredicted(component.ClickSound, uid, args.Performer,
            component.ClickSound?.Params.WithVolume(PeelClickVolume));
        _transformSystem.SetMapCoordinates(peel, _transformSystem.GetMapCoordinates(uid));
    }

    private bool TryAddPeel(Entity<KsClownCarComponent> car, EntityUid peel, EntityUid user)
    {
        if (TerminatingOrDeleted(car.Owner) || TerminatingOrDeleted(peel))
            return false;

        if (!_containerSystem.TryGetContainer(car.Owner, car.Comp.PeelContainerId, out var container))
            return false;

        var inserted = _handsSystem.IsHolding(user, peel)
            ? _handsSystem.TryDropIntoContainer(user, peel, container)
            : _containerSystem.Insert(peel, container);
        if (!inserted)
            return false;

        if (_gameTiming.IsFirstTimePredicted)
        {
            _popupSystem.PopupEntity(
                KsPopupMessage.Create(PeelLoadedPopup, ("count", container.ContainedEntities.Count)),
                car.Owner,
                user);
        }

        return true;
    }
}
