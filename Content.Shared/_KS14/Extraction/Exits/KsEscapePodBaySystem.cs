using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Power.EntitySystems;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     An escape pod bay refuses to extract anyone while it is unpowered. Both sides answer: the power state is
///         networked, so the client predicts the refusal.
/// </summary>
public sealed partial class KsEscapePodBaySystem : EntitySystem
{
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;

    [SubscribeLocalEvent]
    private void OnCanExtract(Entity<KsEscapePodBayComponent> entity, ref KsCanExtractEvent args)
    {
        if (entity.Comp.Spent)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.SpentMessage));
            return;
        }

        if (!_powerReceiverSystem.IsPowered(entity.Owner))
            args.Refuse(KsPopupMessage.Create(entity.Comp.NoPowerMessage), entity.Comp.NoPowerSound);
    }

    /// <summary>
    ///     The bay's pod has gone: the bay refuses everyone from now, and its cradle shows empty. A bay that is not
    ///         <see cref="KsEscapePodBayComponent.SingleUse"/> stays as it was.
    /// </summary>
    public void Spend(Entity<KsEscapePodBayComponent> entity)
    {
        if (!entity.Comp.SingleUse || entity.Comp.Spent)
            return;

        entity.Comp.Spent = true;
        Dirty(entity);
        _appearanceSystem.SetData(entity, KsEscapePodBayVisuals.Spent, true);
    }
}
