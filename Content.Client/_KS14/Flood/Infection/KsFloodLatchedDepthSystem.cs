using Content.Client._KS14.SpriteDepth;
using Content.Client._KS14.Standing;
using Content.Client.DamageState;
using Robust.Client.GameObjects;
using Content.Shared._KS14.Flood.Infection;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._KS14.Flood.Infection;

/// <summary>
/// Draws latched infectors above their hosts.
/// </summary>
/// <remarks>
/// Listens on <see cref="KsFloodLatchedComponent"/>, which everyone nearby is sent. <see cref="KsFloodInfectorComponent"/>
/// is only on the client of the infector's own player.
/// </remarks>
public sealed partial class KsFloodLatchedDepthSystem : EntitySystem
{
    [Dependency] private KsDrawDepthSystem _drawDepthSystem = default!;
    [Dependency] private KsFloodLatchSystem _latchSystem = default!;

    [SubscribeLocalEvent]
    private void OnKsFloodAttached(Entity<KsFloodLatchedComponent> entity, ref KsFloodAttachedEvent args)
        => _drawDepthSystem.Refresh(entity.Owner);

    [SubscribeLocalEvent]
    private void OnKsFloodDetached(Entity<KsFloodLatchedComponent> entity, ref KsFloodDetachedEvent args)
        => _drawDepthSystem.Refresh(entity.Owner);

    // The base depth is put back before the appearance handlers that save it, so it is raised again after them.
    [SubscribeLocalEvent(after: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnAppearanceChange(Entity<KsFloodLatchedComponent> entity, ref AppearanceChangeEvent args)
        => _drawDepthSystem.Refresh(entity.Owner);

    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsFloodLatchedComponent> entity, ref KsGetDrawDepthEvent args)
    {
        if (_latchSystem.IsLatched(entity))
            args.RaiseTo((int)DrawDepth.OverMobs);
    }
}
