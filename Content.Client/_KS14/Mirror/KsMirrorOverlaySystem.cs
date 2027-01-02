using Content.Client._KS14.Graphics;
using Content.Shared._KS14.IoC;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Mirror;

public sealed partial class KsMirrorOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;

    private static readonly ProtoId<ShaderPrototype> StencilResetId = "KsMirrorStencilReset";
    private static readonly ProtoId<ShaderPrototype> StencilMaskId = "KsMirrorStencilMask";
    private static readonly ProtoId<ShaderPrototype> ReflectionId = "KsMirrorReflection";

    public override void Initialize()
    {
        base.Initialize();
        _systemCollectionHookManager.HookAction(OnDependenciesReady);
    }

    private void OnDependenciesReady(IDependencyCollection dependencyCollection)
    {
        var overlay = new KsMirrorOverlay(
            ProtoMan.Index(StencilResetId).Instance(),
            ProtoMan.Index(StencilMaskId).Instance(),
            ProtoMan.Index(ReflectionId).Instance()
        );

        dependencyCollection.InjectDependencies(overlay, oneOff: true);
        _overlayManager.AddOverlay(overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayManager.KsRemoveAndDisposeOverlay<KsMirrorOverlay>();
    }
}
