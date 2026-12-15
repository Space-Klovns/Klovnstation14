using Content.Shared._KS14.Extraction.Deployment;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Keeps a shimmer on a raid fixture (the deploy pad, an extraction point) for as long as anyone holds on to it.
///         A holder who is deleted mid-hold never raises the end, so each holder wears a
///         <see cref="KsRaidChargeHolderComponent"/> whose shutdown lets go for them.
/// </summary>
public sealed partial class KsRaidChargeShimmerSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnChargeStarted(Entity<TransformComponent> entity, ref KsRaidChargeStartedEvent args)
    {
        EnsureComp<KsRaidChargeHolderComponent>(args.UserUid).Fixtures.Add(entity);

        var shimmer = EnsureComp<KsRaidChargeShimmerComponent>(entity);
        if (!shimmer.Users.Add(args.UserUid) || shimmer.Users.Count > 1 || !ProtoMan.TryIndex(shimmer.Effects, out var effects))
            return;

        foreach (var effectId in effects.Charge)
        {
            shimmer.Shimmers.Add(SpawnAttachedTo(effectId, entity.Comp.Coordinates));
        }
    }

    [SubscribeLocalEvent]
    private void OnChargeEnded(Entity<KsRaidChargeShimmerComponent> entity, ref KsRaidChargeEndedEvent args)
    {
        if (TryComp<KsRaidChargeHolderComponent>(args.UserUid, out var holder))
        {
            holder.Fixtures.Remove(entity);
            if (holder.Fixtures.Count == 0)
                RemCompDeferred<KsRaidChargeHolderComponent>(args.UserUid);
        }

        LetGo(entity, args.UserUid);
    }

    [SubscribeLocalEvent]
    private void OnHolderShutdown(Entity<KsRaidChargeHolderComponent> entity, ref ComponentShutdown args)
    {
        foreach (var fixtureUid in entity.Comp.Fixtures)
        {
            if (TryComp<KsRaidChargeShimmerComponent>(fixtureUid, out var shimmer))
                LetGo((fixtureUid, shimmer), entity.Owner);
        }
    }

    private void LetGo(Entity<KsRaidChargeShimmerComponent> entity, EntityUid userUid)
    {
        // Removal is deferred: a stray second end finds it still stored.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        entity.Comp.Users.Remove(userUid);
        if (entity.Comp.Users.Count > 0)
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
