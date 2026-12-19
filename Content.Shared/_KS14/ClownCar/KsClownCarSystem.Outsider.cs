using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Random.Helpers;
using Content.Shared.Interaction;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    private const int EjectRollDiscriminator = 0x5C2F;

    // A by-value class event: the engine has Entity<T> handlers only for ref events.
    [SubscribeLocalEvent]
    private void OnInteractHand(EntityUid uid, KsClownCarComponent component, InteractHandEvent args)
    {
        if (args.Handled || IsOccupant((uid, component), args.User))
            return;

        args.Handled = true;
        var car = (uid, component);

        _audioSystem.PlayPredicted(component.ClickSound, uid, args.User);

        var driver = component.Driver;
        if (driver != null && RollsDriverEject(car))
        {
            _audioSystem.PlayPredicted(component.ShoveSound, uid, args.User);
            if (_gameTiming.IsFirstTimePredicted)
            {
                _popupSystem.PopupEntity(
                    KsPopupMessage.Create(PulledDriverPopup, ("driver", driver.Value), ("user", args.User)),
                    uid,
                    args.User);
            }

            EjectDriver(car, component.EjectKnockdown);
            return;
        }

        if (component.Occupants.Count > 0)
        {
            if (_gameTiming.IsFirstTimePredicted)
            {
                _popupSystem.PopupEntity(
                    KsPopupMessage.Create(EjectedAllPopup, ("user", args.User)),
                    uid,
                    args.User);
            }

            EjectAllOutsider(car, component.EjectKnockdown);
        }
        else if (_gameTiming.IsFirstTimePredicted)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(NothingInsidePopup), uid, args.User);
        }
    }

    private bool RollsDriverEject(Entity<KsClownCarComponent> car)
    {
        var random = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
            (int) _gameTiming.CurTick.Value,
            KsSharedRandomExtensions.GetNetId(car.Owner, EntityManager),
            EjectRollDiscriminator);
        return random.NextSingle() < car.Comp.EjectDriverChance;
    }
}
