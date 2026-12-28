using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids.Components;
using Content.Shared.Item.ItemToggle;
using Robust.Shared.Audio.Systems;

namespace Content.Shared.Fluids;

public sealed partial class SpraySafetySystem : EntitySystem
{
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SpraySafetyComponent, SolutionTransferAttemptEvent>(OnTransferAttempt);
        SubscribeLocalEvent<SpraySafetyComponent, SolutionTransferredEvent>(OnTransferred);
        SubscribeLocalEvent<SpraySafetyComponent, SprayAttemptEvent>(OnSprayAttempt);
    }

    private void OnTransferAttempt(Entity<SpraySafetyComponent> ent, ref SolutionTransferAttemptEvent args)
    {
        var (uid, comp) = ent;
        if (uid == args.To && !_toggle.IsActivated(uid))
            args.Cancel(Content.Shared._KS14.PopupLocalization.KsPopupMessage.Create /* KS14: localize popups on the recipient */(comp.Popup));
    }

    private void OnTransferred(Entity<SpraySafetyComponent> ent, ref SolutionTransferredEvent args)
    {
        _audio.PlayPredicted(ent.Comp.RefillSound, ent, args.User);
    }

    private void OnSprayAttempt(Entity<SpraySafetyComponent> ent, ref SprayAttemptEvent args)
    {
        if (_toggle.IsActivated(ent.Owner) || args.Cancelled)
            return;

        args.Cancel();
        args.CancelPopupMessage = /* KS14: Loc.GetString(ent.Comp.Popup) -> the id, SharedSpraySystem localizes it on the recipient */ ent.Comp.Popup;
    }
}
