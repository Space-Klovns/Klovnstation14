using Content.Client._KS14.Flood.Forms;
using Content.Client._KS14.SpriteDepth;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;

namespace Content.Client._KS14.Flood.Infection;

/// <summary>
/// Draws latched infectors above their hosts.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;

    private readonly List<Entity<KsFloodFormComponent>> _fallenForms = new();

    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsFloodInfectorComponent> entity, ref KsGetDrawDepthEvent args)
    {
        if (BuckleQuery.TryComp(entity, out var buckleComponent) && buckleComponent.BuckledTo is { } hostUid &&
            HostQuery.HasComp(hostUid))
            args.RaiseTo((int)Shared.DrawDepth.DrawDepth.OverMobs);
    }

    /// <inheritdoc/>
    public override bool TryReanimate(Entity<KsFloodInfectorComponent> entity)
    {
        if (!_formSystem.CanAct(entity))
            return false;

        _formSystem.GetFallenFormsInReach(entity, entity.Comp.ReanimateRange, _fallenForms);
        return _fallenForms.Count > 0;
    }

    /// <inheritdoc/>
    public override bool TryLatch(Entity<KsFloodInfectorComponent> entity, EntityUid targetUid)
        => CanLatch(entity, targetUid);
}
