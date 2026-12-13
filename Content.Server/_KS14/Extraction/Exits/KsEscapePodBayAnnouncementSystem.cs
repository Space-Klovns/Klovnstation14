using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Content.Shared.Power;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     The escape pod bay's own voice when its power goes or returns: a line and a sound for everyone near. Silent
///         while its raid is not open, as a bay powers up and down as the raid is made and closed. A room of several
///         bays has one that speaks (<see cref="KsEscapePodBayComponent.Announces"/>), so it speaks once.
/// </summary>
public sealed partial class KsEscapePodBayAnnouncementSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<KsEscapePodBayComponent> entity, ref PowerChangedEvent args)
    {
        if (!entity.Comp.Announces || !TryComp<KsExtractionPointComponent>(entity, out var pointComponent) || !pointComponent.Live)
            return;

        var message = args.Powered ? entity.Comp.PowerRestoredMessage : entity.Comp.PowerLostMessage;
        var sound = args.Powered ? entity.Comp.PowerRestoredSound : entity.Comp.PowerLostSound;

        _popupSystem.PopupEntity(KsPopupMessage.Create(message), entity, type: PopupType.Medium);
        _audioSystem.PlayPvs(sound, entity);
    }
}
