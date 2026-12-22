using Content.Client._KS14.Graphics;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.IoC;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Flood.Biomass;

/// <inheritdoc/>
public sealed partial class KsFloodGrowthSystem : KsSharedFloodGrowthSystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _hookManager = default!;

    public override void Initialize()
    {
        base.Initialize();
        _hookManager.HookAction(dependencies =>
        {
            var overlay = new KsFloodGrowthTimerOverlay();
            dependencies.InjectDependencies(overlay, oneOff: true);
            _overlayManager.AddOverlay(overlay);
        });
    }

    public override void Shutdown()
    {
        _overlayManager.KsRemoveAndDisposeOverlay<KsFloodGrowthTimerOverlay>();
        base.Shutdown();
    }
}
