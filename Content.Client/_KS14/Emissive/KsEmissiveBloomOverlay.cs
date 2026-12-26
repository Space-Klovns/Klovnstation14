using System.Numerics;
using Content.Shared._KS14.CCVar;
using Robust.Client.Graphics;
using Robust.Shared;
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
    private static readonly ProtoId<ShaderPrototype> BlurShader = "KsEmissiveBloomBlur";

    // Below FOV, so the bloom is hidden with everything else out of view.
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    private ShaderInstance? _shader;

    // One per direction, since a shader's parameters are only read once it is drawn.
    private ShaderInstance? _horizontalBlurShader;
    private ShaderInstance? _verticalBlurShader;
    private float _kernelFactor = float.NaN;
    private bool _hasKernel;

    // The render target callback and what it reads, held here so no closure is allocated every frame.
    private readonly Action _drawBlurPass;
    private DrawingHandleWorld _worldHandle = default!;
    private IRenderTexture _blurSource = default!;
    private ShaderInstance _blurShader = default!;

    private bool _enabled;
    private float _strength;
    private float _radius;
    private float _blurFactor;
    private bool _occlusion;

    private Action<bool>? _enabledHandler;
    private Action<float>? _strengthHandler;
    private Action<float>? _radiusHandler;
    private Action<float>? _blurFactorHandler;
    private Action<bool>? _occlusionHandler;

    public KsEmissiveBloomOverlay()
    {
        _drawBlurPass = DrawBlurPass;
    }

    public void SubscribeCVars()
    {
        _enabledHandler = value => _enabled = value;
        _strengthHandler = value => _strength = value;
        _radiusHandler = value => _radius = value;
        _blurFactorHandler = value => _blurFactor = value;
        _occlusionHandler = value => _occlusion = value;
        _configurationManager.OnValueChanged(KsCCVars.EmissiveBloom, _enabledHandler, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.EmissiveBloomStrength, _strengthHandler, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.EmissiveBloomRadius, _radiusHandler, invokeImmediately: true);
        _configurationManager.OnValueChanged(CVars.LightBlurFactor, _blurFactorHandler, invokeImmediately: true);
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

        Blur(args.WorldHandle, args.Viewport, target, blurBuffer);

        _shader ??= _prototypeManager.Index(Shader).InstanceUnique();
        _shader.SetParameter("strength", _strength);

        // The light target has a skirt of pixels that isn't a fixed distance in the world, so only the part the viewport
        //      covers is stretched over its bounds, or the glow drifts from its source with zoom.
        var worldHandle = args.WorldHandle;
        worldHandle.UseShader(_shader);
        worldHandle.DrawTextureRectRegion(target.Texture, args.WorldBounds, subRegion: subRegion);

        worldHandle.UseShader(null);
    }

    private void Blur(DrawingHandleWorld worldHandle, IClydeViewport viewport, IRenderTexture target, IRenderTexture blurBuffer)
    {
        // IClyde.BlurRenderTarget's own radius, in texels.
        var eye = viewport.Eye!;
        var cameraSize = eye.Zoom.Y * viewport.Size.Y / viewport.RenderScale.Y / EyeManager.PixelsPerMeter;
        var factor = _blurFactor * _radius / cameraSize * target.Size.Y;
        if (factor != _kernelFactor)
        {
            _kernelFactor = factor;
            _hasKernel = KsBloomBlurKernel.TryCreate(factor, out var kernel);
            if (_hasKernel)
            {
                SetKernel(ref _horizontalBlurShader, Vector2.UnitX, kernel);
                SetKernel(ref _verticalBlurShader, Vector2.UnitY, kernel);
            }
        }

        if (!_hasKernel)
        {
            _clyde.BlurRenderTarget(viewport, target, blurBuffer, eye, _radius);
            return;
        }

        _worldHandle = worldHandle;
        DrawBlurPass(target, blurBuffer, _horizontalBlurShader!);
        DrawBlurPass(blurBuffer, target, _verticalBlurShader!);
    }

    private void SetKernel(ref ShaderInstance? shader, Vector2 direction, KsBloomBlurKernel kernel)
    {
        shader ??= _prototypeManager.Index(BlurShader).InstanceUnique();
        shader.SetParameter("direction", direction);
        shader.SetParameter("centreWeight", kernel.CentreWeight);
        shader.SetParameter("tapOffsets", kernel.TapOffsets);
        shader.SetParameter("tapWeights", kernel.TapWeights);
    }

    private void DrawBlurPass(IRenderTexture source, IRenderTexture destination, ShaderInstance shader)
    {
        _blurSource = source;
        _blurShader = shader;
        _worldHandle.RenderInRenderTarget(destination, _drawBlurPass, null); // the whole of it is drawn over, so no clear
    }

    private void DrawBlurPass()
    {
        // A world handle draws textures upside down in a target's frame, which the second pass undoes.
        _worldHandle.SetTransform(Matrix3x2.Identity);
        _worldHandle.UseShader(_blurShader);
        _worldHandle.DrawTextureRect(_blurSource.Texture, Box2.FromDimensions(Vector2.Zero, _blurSource.Size));
        _worldHandle.UseShader(null);
    }

    protected override void DisposeBehavior()
    {
        if (_enabledHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloom, _enabledHandler);
        if (_strengthHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloomStrength, _strengthHandler);
        if (_radiusHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloomRadius, _radiusHandler);
        if (_blurFactorHandler != null)
            _configurationManager.UnsubValueChanged(CVars.LightBlurFactor, _blurFactorHandler);
        if (_occlusionHandler != null)
            _configurationManager.UnsubValueChanged(KsCCVars.EmissiveBloomOcclusion, _occlusionHandler);

        _shader?.Dispose();
        _horizontalBlurShader?.Dispose();
        _verticalBlurShader?.Dispose();
        base.DisposeBehavior();
    }
}
