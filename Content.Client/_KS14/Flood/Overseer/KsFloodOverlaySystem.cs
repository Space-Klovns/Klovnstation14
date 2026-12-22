using Content.Client._KS14.Graphics;
using Content.Shared._KS14.IoC;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Flood.Overseer;

/// <summary>
/// Adds and removes <see cref="KsFloodOverlay"/>.
/// </summary>
public sealed partial class KsFloodOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _hookManager = default!;

    public override void Initialize()
    {
        base.Initialize();
        _hookManager.HookAction(dependencies =>
        {
            var overlay = new KsFloodOverlay();
            dependencies.InjectDependencies(overlay, oneOff: true);
            _overlayManager.AddOverlay(overlay);
        });
    }

    public override void Shutdown()
    {
        _overlayManager.KsRemoveAndDisposeOverlay<KsFloodOverlay>();
        base.Shutdown();
    }
}
