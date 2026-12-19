using Content.Client._KS14.SpriteDepth;
using Content.Shared.Buckle.Components;
using Content.Client._KS14.Graphics;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.IoC;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Flood;

public sealed partial class KsFloodSystem : SharedKsFloodSystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SystemCollectionHookManager _hooks = default!;

    public override void Initialize()
    {
        base.Initialize();
        _hooks.HookAction(dependencies =>
        {
            var overlay = new KsFloodGrowthOverlay();
            dependencies.InjectDependencies(overlay, oneOff: true);
            _overlays.AddOverlay(overlay);
        });
    }

    [SubscribeLocalEvent]
    private void OnDepth(Entity<KsFloodFormComponent> ent, ref KsGetDrawDepthEvent args)
    {
        if (ent.Comp.Form == FloodForm.Infector && TryComp<BuckleComponent>(ent.Owner, out var buckle) &&
            buckle.BuckledTo is { } host && HasComp<KsFloodHostComponent>(host))
            args.RaiseTo((int)Shared.DrawDepth.DrawDepth.OverMobs);
    }

    public override void Shutdown()
    {
        _overlays.KsRemoveAndDisposeOverlay<KsFloodGrowthOverlay>();
        base.Shutdown();
    }

    // Predict the action cooldown only. The client cannot see the entire hive
    // to check population limits, and must never replace a player or their mind.
    protected override bool TryChangeHive(EntityUid uid, FloodAbility ability) => true;
}
