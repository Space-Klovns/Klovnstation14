using Content.Server._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Biomass;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Bursts swollen spore traps.
/// </summary>
public sealed partial class KsFloodSporeTrapSystem : KsSharedFloodSporeTrapSystem
{
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodSporeTrapComponent>();
        while (query.MoveNext(out var uid, out var sporeTrapComponent))
        {
            if (sporeTrapComponent.BurstAt is { } burstAt && GameTiming.CurTime >= burstAt &&
                !EntityManager.IsQueuedForDeletion(uid))
                Burst((uid, sporeTrapComponent));
        }
    }

    /// <summary>
    /// Releases the trap's infectors. If the hive is full the trap swells on, and tries again until there is room.
    /// </summary>
    private void Burst(Entity<KsFloodSporeTrapComponent> entity)
    {
        if (_releaseSystem.ReleaseInfectors(entity, entity.Comp.InfectorPrototype, entity.Comp.Infectors) == 0)
        {
            entity.Comp.BurstAt = GameTiming.CurTime + entity.Comp.SwellTime;
            Dirty(entity);
            return;
        }

        _audioSystem.PlayPvs(entity.Comp.BurstSound, Transform(entity).Coordinates);
        QueueDel(entity);
    }
}
