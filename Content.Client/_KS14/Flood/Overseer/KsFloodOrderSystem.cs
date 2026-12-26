using Content.Client._KS14.Graphics;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.IoC;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodOrderSystem : KsSharedFloodOrderSystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _hookManager = default!;

    public override void Initialize()
    {
        base.Initialize();
        _hookManager.HookAction(dependencies =>
        {
            var overlay = new KsFloodOrderOverlay();
            dependencies.InjectDependencies(overlay, oneOff: true);
            _overlayManager.AddOverlay(overlay);
        });
    }

    public override void Shutdown()
    {
        _overlayManager.KsRemoveAndDisposeOverlay<KsFloodOrderOverlay>();
        base.Shutdown();
    }
}
