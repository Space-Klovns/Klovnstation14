using Content.Shared._KS14.Extraction.Deployment;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Keeps a shimmer on a raid fixture (the deploy pad, an extraction point) for as long as anyone holds on to it.
/// </summary>
public sealed partial class KsRaidChargeShimmerSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnChargeStarted(EntityUid uid, TransformComponent transformComponent, ref KsRaidChargeStartedEvent args)
    {
        var shimmer = EnsureComp<KsRaidChargeShimmerComponent>(uid);
        shimmer.Users++;

        if (shimmer.Users > 1 || !ProtoMan.TryIndex(shimmer.Effects, out var effects))
            return;

        foreach (var effectId in effects.Charge)
        {
            shimmer.Shimmers.Add(SpawnAttachedTo(effectId, transformComponent.Coordinates));
        }
    }

    [SubscribeLocalEvent]
    private void OnChargeEnded(Entity<KsRaidChargeShimmerComponent> entity, ref KsRaidChargeEndedEvent args)
    {
        entity.Comp.Users--;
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
