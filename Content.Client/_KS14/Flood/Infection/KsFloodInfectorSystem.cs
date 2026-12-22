using Content.Client._KS14.SpriteDepth;
using Content.Shared._KS14.Flood.Infection;

namespace Content.Client._KS14.Flood.Infection;

/// <summary>
/// Draws latched infectors above their hosts.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsFloodInfectorComponent> entity, ref KsGetDrawDepthEvent args)
    {
        if (BuckleQuery.TryComp(entity, out var buckleComponent) && buckleComponent.BuckledTo is { } hostUid &&
            HostQuery.HasComp(hostUid))
            args.RaiseTo((int)Shared.DrawDepth.DrawDepth.OverMobs);
    }

    /// <inheritdoc/>
    protected override bool TryReanimate(Entity<KsFloodInfectorComponent> entity) => CanAct(entity);

    /// <inheritdoc/>
    protected override bool TryLatch(Entity<KsFloodInfectorComponent> entity, EntityUid targetUid)
        => CanLatch(entity, targetUid);
}
