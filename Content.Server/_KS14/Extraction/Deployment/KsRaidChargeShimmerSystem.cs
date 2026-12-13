using Content.Shared._KS14.Extraction.Deployment;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Keeps a shimmer on a raid fixture (the deploy pad, an extraction point) for as long as anyone holds on to it.
/// </summary>
public sealed partial class KsRaidChargeShimmerSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnChargeStarted(Entity<TransformComponent> entity, ref KsRaidChargeStartedEvent args)
    {
        var shimmer = EnsureComp<KsRaidChargeShimmerComponent>(entity);
        shimmer.Users++;

        if (shimmer.Users > 1 || !ProtoMan.TryIndex(shimmer.Effects, out var effects))
            return;

        foreach (var effectId in effects.Charge)
        {
            shimmer.Shimmers.Add(SpawnAttachedTo(effectId, entity.Comp.Coordinates));
        }
    }

    [SubscribeLocalEvent]
    private void OnChargeEnded(Entity<KsRaidChargeShimmerComponent> entity, ref KsRaidChargeEndedEvent args)
    {
        // Removal is deferred: a stray second end finds it still stored.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        entity.Comp.Users = Math.Max(0, entity.Comp.Users - 1);
        if (entity.Comp.Users > 0)
            return;

        RemCompDeferred<KsRaidChargeShimmerComponent>(entity);
    }

    /// <summary>
    ///     Also when the fixture itself goes while held.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnShimmerShutdown(Entity<KsRaidChargeShimmerComponent> entity, ref ComponentShutdown args)
    {
        foreach (var shimmerUid in entity.Comp.Shimmers)
        {
            QueueDel(shimmerUid);
        }
    }
}
