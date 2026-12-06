using System.Linq;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Flash;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     Blows out the night vision of a viewer who is flashed.
/// </summary>
public sealed partial class PhosphorNightVisionRecipientSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<PhosphorNightVisionComponent> _nightVisionQuery = default!;

    [SubscribeLocalEvent]
    private void OnAfterFlashed(Entity<PhosphorNightVisionRecipientComponent> entity, ref AfterFlashedEvent args)
    {
        if (entity.Owner != args.Target)
            return;

        entity.Comp.LastFlashTime = _gameTiming.CurTime;
        entity.Comp.LastFlashDuration = args.FlashDuration;
        Dirty(entity);

        if (!_gameTiming.IsFirstTimePredicted)
            return;

        // Only through night vision that is switched on.
        if (!entity.Comp.SourceUids.Any(sourceUid => _nightVisionQuery.TryComp(sourceUid, out var nightVisionComponent) && nightVisionComponent.Enabled))
            return;

        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-phosphor-nightvision-popup-flash"), entity, entity);
    }
}
