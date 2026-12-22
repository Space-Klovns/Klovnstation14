using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared._KS14.Flood.Carrier;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood.Carrier;

/// <summary>
/// Ruptures carriers.
/// </summary>
public sealed partial class KsFloodCarrierSystem : KsSharedFloodCarrierSystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodReleaseSystem _releaseSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsFloodCarrierComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            Rupture(entity);
    }

    /// <inheritdoc/>
    public override void Rupture(Entity<KsFloodCarrierComponent> entity)
    {
        if (EntityManager.IsQueuedForDeletion(entity))
            return;

        _releaseSystem.ReleaseSpores(entity.Owner);
        var count = entity.Comp.Infectors.Next(_random);
        if (_mindSystem.TryGetMind(entity, out var mindId, out var mindComponent))
        {
            // Preserve the player even if no more autonomous infectors are allowed.
            var infectorUid = SpawnAtPosition(KsFloodReleaseSystem.InfectorPrototype, Transform(entity).Coordinates);
            _mindSystem.TransferTo(mindId, infectorUid, mind: mindComponent);
            count--;
        }

        _releaseSystem.ReleaseInfectors(entity, KsFloodReleaseSystem.InfectorPrototype, count, scatterRadius: entity.Comp.ScatterRadius);
        QueueDel(entity);
    }
}
