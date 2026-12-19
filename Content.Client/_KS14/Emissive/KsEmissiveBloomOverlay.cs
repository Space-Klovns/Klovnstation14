using Content.Shared._KS14.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Emissive;

/// <summary>
///     Bloom for emissive layers: blurs the glow <see cref="EmissiveOverlay"/> drew this frame and adds it over the lit
///         world, so glowing things are brighter than their own colour and spread a halo, even in darkness. Draws
///         nothing of its own, so it costs no CPU work per entity.
/// </summary>
public sealed partial class KsEmissiveBloomOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Shader = "KsAdditive";

    // Below FOV, so the bloom is hidden with everything else out of view.
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    private ShaderInstance? _shader;

    private bool _enabled;
    private float _strength;
    private float _radius;
    private bool _occlusion;

    private Action<bool>? _enabledHandler;
    private Action<float>? _strengthHandler;
    private Action<float>? _radiusHandler;
    private Action<bool>? _occlusionHandler;

    public void SubscribeCVars()
    {
        _enabledHandler = value => _enabled = value;
        _strengthHandler = value => _strength = value;
        _radiusHandler = value => _radius = value;
        _occlusionHandler = value => _occlusion = value;
        _configurationManager.OnValueChanged(KsCCVars.EmissiveBloom, _enabledHandler, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.EmissiveBloomStrength, _strengthHandler, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.EmissiveBloomRadius, _radiusHandler, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.EmissiveBloomOcclusion, _occlusionHandler, invokeImmediately: true);
    }

    /// <summary>
    ///     Whether bloom is drawn, so <see cref="EmissiveOverlay"/> fills the bloom target only when it is.
    /// </summary>
    public bool Active => _enabled && _strength > 0f;

    /// <summary>
    ///     Whether sprites drawn over an emitter cover its bloom too (<see cref="KsCCVars.EmissiveBloomOcclusion"/>).
    /// </summary>
    public bool Occlusion => _occlusion;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        // Not in a z-level light capture: the additive blend writes alpha, which the capture reads as floor, so every
        //      hole under a bloom would stop letting light through.
        return Active && args.Viewport.Eye != null && !Content.Client._KS14.ZLevel.KsZLevelRenderPass.Capture;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!OverlayManager.TryGetOverlay<EmissiveOverlay>(out var emissiveOverlay)
            || !emissiveOverlay.TryGetGlow(args.Viewport, out var target, out var blurBuffer, out var subRegion))
            return;

        _clyde.BlurRenderTarget(args.Viewport, target, blurBuffer, args.Viewport.Eye!, _radius);

        _shader ??= _prototypeManager.Index(Shader).InstanceUnique();
        _shader.SetParameter("strength", _strength);

        // The light target has a skirt of pixels that isn't a fixed distance in the world, so only the part the viewport
        //      covers is stretched over its bounds, or the glow drifts from its source with zoom.
        var worldHandle = args.WorldHandle;
        worldHandle.UseShader(_shader);
        worldHandle.DrawTextureRectRegion(target.Texture, args.WorldBounds, subRegion: subRegion);

        worldHandle.UseShader(null);
    }

    protected override void DisposeBehavior()
    {
        if (_enabledHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloom, _enabledHandler);
        if (_strengthHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloomStrength, _strengthHandler);
        if (_radiusHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloomRadius, _radiusHandler);
        if (_occlusionHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloomOcclusion, _occlusionHandler);

        _shader?.Dispose();
        base.DisposeBehavior();
    }
}
