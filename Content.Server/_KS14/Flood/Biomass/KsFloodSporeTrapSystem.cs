using Content.Server._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Makes spore traps swell and burst.
/// </summary>
public sealed partial class KsFloodSporeTrapSystem : KsSharedFloodSporeTrapSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodBiomassSystem _biomassSystem = default!;
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodSporeTrapComponent>();
        while (query.MoveNext(out var uid, out var sporeTrapComponent))
        {
            if (sporeTrapComponent.BurstAt is { } burstAt && _gameTiming.CurTime >= burstAt &&
                !EntityManager.IsQueuedForDeletion(uid) && _biomassSystem.IsSupported(uid))
                Burst((uid, sporeTrapComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnStepTriggered(Entity<KsFloodSporeTrapComponent> entity, ref StepTriggeredOnEvent args)
    {
        if (entity.Comp.BurstAt != null)
            return;

        entity.Comp.BurstAt = _gameTiming.CurTime + entity.Comp.SwellTime;
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-spores-swelling"), entity);
    }

    /// <summary>
    /// Releases the trap's infectors. If the hive is full the trap stays, and can be set off again.
    /// </summary>
    private void Burst(Entity<KsFloodSporeTrapComponent> entity)
    {
        entity.Comp.BurstAt = null;
        if (_releaseSystem.ReleaseInfectors(entity, entity.Comp.Infectors) == 0)
            return;

        _audioSystem.PlayPvs(entity.Comp.BurstSound, Transform(entity).Coordinates);
        QueueDel(entity);
    }
}
