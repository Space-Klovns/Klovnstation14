using Content.Client._KS14.Flood.Forms;
using Content.Client._KS14.SpriteDepth;
using Content.Client._KS14.Standing;
using Content.Client.DamageState;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Flood.Infection;

/// <summary>
/// Draws latched infectors above their hosts.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [Dependency] private KsDrawDepthSystem _drawDepthSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;

    private readonly List<Entity<KsFloodFormComponent>> _fallenForms = new();

    [SubscribeLocalEvent]
    private void OnLatched(Entity<KsFloodInfectorComponent> entity, ref KsFloodAttachedEvent args)
        => _drawDepthSystem.Refresh(entity.Owner);

    /// <inheritdoc/>
    protected override void EndFeeding(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        base.EndFeeding(entity, hostUid);
        _drawDepthSystem.Refresh(entity.Owner);
    }

    // The base depth is put back before the appearance handlers that save it, so it is raised again after them.
    [SubscribeLocalEvent(after: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnAppearanceChange(Entity<KsFloodLatchedComponent> entity, ref AppearanceChangeEvent args)
        => _drawDepthSystem.Refresh(entity.Owner);

    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsFloodLatchedComponent> entity, ref KsGetDrawDepthEvent args)
    {
        if (LatchSystem.IsLatched(entity))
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
}
