using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;

namespace Content.Client.Light.EntitySystems;

public sealed partial class PlanetLightSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfgManager = default!;
    [Dependency] private IOverlayManager _overlayMan = default!;

    /// <summary>
    /// Enables / disables the ambient occlusion overlay.
    /// </summary>
    public bool AmbientOcclusion
    {
        get => _ambientOcclusion;
        set
        {
            if (_ambientOcclusion == value)
                return;

            _ambientOcclusion = value;

            if (value)
            {
                // KS14 start: the surface overlay draws what the AO overlay builds, so they come and go together
                var ambientOcclusionOverlay = new AmbientOcclusionOverlay();
                _ksAmbientOcclusionOverlay = ambientOcclusionOverlay; // KS14: disposed when removed
                _overlayMan.AddOverlay(ambientOcclusionOverlay);
                _overlayMan.AddOverlay(new Content.Client._KS14.Light.KsSurfaceAmbientOcclusionOverlay(ambientOcclusionOverlay));
                // KS14 end
            }
            else
            {
                _overlayMan.RemoveOverlay<AmbientOcclusionOverlay>();
                Content.Client._KS14.Graphics.KsOverlayManagerExtensions.KsRemoveAndDisposeOverlay<Content.Client._KS14.Light.KsSurfaceAmbientOcclusionOverlay>(_overlayMan); // KS14: disposed too, freeing its unique shader
                // KS14 start: removing an overlay doesn't dispose it, and only disposing it lets go of its cvar
                //      subscriptions and render targets.
                _ksAmbientOcclusionOverlay?.Dispose();
                _ksAmbientOcclusionOverlay = null;
                // KS14 end
            }
        }
    }

    private bool _ambientOcclusion;

    private AmbientOcclusionOverlay? _ksAmbientOcclusionOverlay; // KS14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GetClearColorEvent>(OnClearColor);

        Subs.CVar/* KS14: unsubscribed at shutdown */(_cfgManager, CCVars.AmbientOcclusion, val =>
        {
            AmbientOcclusion = val;
        }, invokeImmediately: true /* KS14: named */);

        _overlayMan.AddOverlay(new BeforeLightTargetOverlay());
        _overlayMan.AddOverlay(new RoofOverlay(EntityManager));
        _overlayMan.AddOverlay(new TileEmissionOverlay(EntityManager));
        _overlayMan.AddOverlay(new LightBlurOverlay());
        _overlayMan.AddOverlay(new SunShadowOverlay());
        _overlayMan.AddOverlay(new AfterLightTargetOverlay());
    }

    private void OnClearColor(ref GetClearColorEvent ev)
    {
        ev.Color = Color.Transparent;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayMan.RemoveOverlay<BeforeLightTargetOverlay>();
        _overlayMan.RemoveOverlay<RoofOverlay>();
        _overlayMan.RemoveOverlay<TileEmissionOverlay>();
        _overlayMan.RemoveOverlay<LightBlurOverlay>();
        _overlayMan.RemoveOverlay<SunShadowOverlay>();
        _overlayMan.RemoveOverlay<AfterLightTargetOverlay>();
        AmbientOcclusion = false; // KS14: removes and disposes the AO overlays, which held this connection's entities
    }
}
