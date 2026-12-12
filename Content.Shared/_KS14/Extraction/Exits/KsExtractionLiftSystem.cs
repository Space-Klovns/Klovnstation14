using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Power.EntitySystems;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     A lift refuses to extract anyone while it is unpowered. Both sides answer: the power state is networked, so the
///         client predicts the refusal.
/// </summary>
public sealed partial class KsExtractionLiftSystem : EntitySystem
{
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;

    [SubscribeLocalEvent]
    private void OnCanExtract(Entity<KsExtractionLiftComponent> entity, ref KsCanExtractEvent args)
    {
        if (!_powerReceiverSystem.IsPowered(entity.Owner))
            args.Refuse(KsPopupMessage.Create(entity.Comp.NoPowerMessage), entity.Comp.NoPowerSound);
    }
}
