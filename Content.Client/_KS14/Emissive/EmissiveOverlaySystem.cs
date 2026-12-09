using Content.Client._KS14.Graphics;
using Content.Shared._KS14.IoC;
using Robust.Client.Graphics;
using Robust.Shared.IoC;

namespace Content.Client._KS14.Emissive;

public sealed partial class EmissiveOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;

    public override void Initialize()
    {
        base.Initialize();

        _systemCollectionHookManager.HookAction(OnDependenciesReady);
    }

    private void OnDependenciesReady(IDependencyCollection dependencyCollection)
    {
        var overlay = new EmissiveOverlay();
        dependencyCollection.InjectDependencies(overlay, oneOff: true);

        _overlayManager.AddOverlay(overlay);

        var bloomOverlay = new KsEmissiveBloomOverlay();
        dependencyCollection.InjectDependencies(bloomOverlay, oneOff: true);
        bloomOverlay.SubscribeCVars();

        _overlayManager.AddOverlay(bloomOverlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        // Disposed too: removing an overlay doesn't, and the bloom overlay's cvar subscriptions would keep it alive.
        _overlayManager.KsRemoveAndDisposeOverlay<EmissiveOverlay>();
        _overlayManager.KsRemoveAndDisposeOverlay<KsEmissiveBloomOverlay>();
    }
}
