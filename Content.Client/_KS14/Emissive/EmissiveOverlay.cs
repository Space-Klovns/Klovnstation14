using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.OverlayZIndex;
using Content.Client.Graphics;
using Content.Client.Light;
using Content.Shared._KS14;
using Content.Shared._KS14.Emissive;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Profiling;
using Robust.Shared.Prototypes;
using Robust.Shared.Reflection;

namespace Content.Client._KS14.Emissive;

public sealed partial class EmissiveOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Shader = "Emissive";

    public override OverlaySpace Space => OverlaySpace.BeforeLighting;

    [Dependency] private EntityManager _entityManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IReflectionManager _reflectionManager = default!;
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private ProfManager _prof = default!;

    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private Content.Shared.Examine.ExamineSystemShared _examineSystem = default!;
    [Dependency] private KsEmissiveOcclusionSystem _occlusionSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<EmissiveTreeComponent> _emissiveTreeQuery = default!;
    [Dependency] private EntityQuery<EmissiveLayersComponent> _emissiveQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private List<ComponentTreeEntry<EmissiveLayersComponent>> _entities = []; // not readonly: the tree query takes it by ref

    /// <summary>
    ///     One shader per intensity, since the intensity is a parameter and a parameter needs its own instance. Shared by
    ///         every entity with that intensity, so their draws batch together instead of each breaking the batch.
    /// </summary>
    private readonly Dictionary<float, ShaderInstance> _shadersByIntensity = [];
    private List<Entity<MapGridComponent>> _grids = [];
    private readonly List<EntityUid> _treeUids = [];

    private readonly OverlayResourceCache<CachedResources> _resources = new();

    // Lower z-levels are rendered through the same viewport every frame, so they keep their own, smaller bloom targets
    //      rather than resizing the viewer's twice a frame.
    private readonly OverlayResourceCache<CachedResources> _lowerLevelResources = new();

    /// <summary>
    ///     How much smaller the bloom target is on a lower z-level, which is scaled down and blurred afterwards anyway.
    /// </summary>
    private const int LowerLevelBloomDivisor = 4;
    private readonly List<EmissiveDraw> _draws = [];

    // The emission map: in-view emitters that drew a layer, on the grid being gathered and on every grid this pass, and
    //      the sprites drawn over them, in the engine's draw order.
    private List<ComponentTreeEntry<EmissiveLayersComponent>> _inViewEmitters = [];
    private readonly HashSet<EntityUid> _inViewEmitterUids = [];
    private readonly List<KsEmissionSprite> _emissionSprites = [];

    // Scratch: one emission sprite's glowing layers and the colour each emits.
    private readonly List<(SpriteComponent.Layer Layer, Color Color)> _emittingLayers = [];



    public static readonly int ContentZIndex = BeforeLightingZIndex.Emissive.ToZIndex();

    public EmissiveOverlay()
    {
        ZIndex = ContentZIndex;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return args.Viewport.Eye != null;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var worldHandle = args.WorldHandle;

        var lightOverlay = _overlay.GetOverlay<BeforeLightTargetOverlay>();
        var bounds = lightOverlay.EnlargedBounds;
        var lightTarget = lightOverlay.GetCachedForViewport(args.Viewport).EnlargedLightTarget;

        var viewport = args.Viewport;
        var resources = GetResources(viewport);
        resources.Drawn = false;

        var lightScale = viewport.LightRenderTarget.Size / (Vector2)viewport.Size;
        var scale = viewport.RenderScale / (Vector2.One / lightScale);

        var eyeRotation = viewport.Eye!.Rotation;

        // Only bloom is culled by sight, and only when it's drawn and the eye has FOV to match.
        var bloomActive = OverlayManager.TryGetOverlay<KsEmissiveBloomOverlay>(out var bloomOverlay) && bloomOverlay.Active;

        // Whatever is drawn over an emitter covers its bloom too, by drawing it black into the bloom target in sprite
        //      order. Not on a lower z-level: at a quarter of the resolution, scaled down, the difference can't be seen.
        var occludeBloom = bloomActive
            && bloomOverlay!.Occlusion
            && !Content.Client._KS14.ZLevel.KsZLevelRenderPass.LowerLevel;

        using (_prof.Group("Emissive gather"))
        {
            GatherDraws(new GatherView(args.MapId,
                bounds,
                eyeRotation,
                viewport.Eye.Position,
                CullBloom: viewport.Eye.DrawFov && bloomActive,
                occludeBloom));
        }

        if (_draws.Count == 0)
            return;

        DrawLight(worldHandle, lightTarget, lightTarget.GetWorldToLocalMatrix(viewport.Eye, scale));

        if (!bloomActive)
            return;

        // The light target's frame, at its size or, on a lower z-level, a fraction of it. Made only once bloom is on.
        var divisor = Content.Client._KS14.ZLevel.KsZLevelRenderPass.LowerLevel ? LowerLevelBloomDivisor : 1;
        var target = EnsureBloomTargets(resources, lightTarget.Size, viewport.LightRenderTarget.Size, divisor);

        resources.Drawn = true;
        using var bloomGroup = _prof.Group("Emissive bloom draw");
        DrawBloom(worldHandle, target, target.GetWorldToLocalMatrix(viewport.Eye, scale / divisor), eyeRotation, occludeBloom);
    }

    private void DrawLight(DrawingHandleWorld worldHandle, IRenderTexture lightTarget, Matrix3x2 lightMatrix)
    {
        // TODO KS14 EMISSIVE: layers drawn over an emissive layer, on the same sprite included, don't block the light it
        //      casts here; only its bloom is covered (DrawEmissionMap). So a lamp hidden under another layer, such as a
        //      door's open maintenance panel, still lights what is around it.
        worldHandle.RenderInRenderTarget(lightTarget,
            () =>
            {
                ShaderInstance? currentShader = null;
                foreach (var draw in _draws)
                {
                    if (draw.Shader != currentShader)
                    {
                        worldHandle.UseShader(draw.Shader);
                        currentShader = draw.Shader;
                    }

                    worldHandle.SetTransform(draw.LightToWorldMatrix * lightMatrix);
                    worldHandle.DrawTextureRect(draw.Texture, draw.LightBox, modulate: draw.Color);
                }

                worldHandle.UseShader(null);
            }, null);
    }

    private IRenderTexture EnsureBloomTargets(CachedResources resources, Vector2i lightTargetSize, Vector2i viewportLightTargetSize, int divisor)
    {
        var targetSize = Vector2i.ComponentMax(lightTargetSize / divisor, Vector2i.One);
        if (resources.Target?.Size != targetSize)
        {
            resources.Target?.Dispose();
            resources.BlurBuffer?.Dispose();
            var format = new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb);
            resources.Target = _clyde.CreateRenderTarget(targetSize, format, name: "emissive-target");
            resources.BlurBuffer = _clyde.CreateRenderTarget(targetSize, format, name: "emissive-blur-target");
        }

        // The part of the target the viewport covers: the light target's skirt is cropped off, as AfterLightTargetOverlay does.
        var viewportLightSize = viewportLightTargetSize / divisor;
        var halfDiff = (targetSize - viewportLightSize) / 2;
        resources.SubRegion = new UIBox2i(halfDiff.X, halfDiff.Y, viewportLightSize.X + halfDiff.X, viewportLightSize.Y + halfDiff.Y);

        return resources.Target;
    }

    private void DrawBloom(DrawingHandleWorld worldHandle, IRenderTexture target, Matrix3x2 bloomMatrix, Angle eyeRotation, bool occludeBloom)
    {
        worldHandle.RenderInRenderTarget(target,
            () =>
            {
                // Unlit, so it's the layer's own colour. Blended over black, that's colour times alpha, so transparent pixels
                //      add nothing to the blur. The bloom overlay blurs it and adds it on.
                worldHandle.UseShader(_prototypeManager.Index(SpriteSystem.UnshadedId).Instance());
                if (occludeBloom)
                    DrawEmissionMap(worldHandle, bloomMatrix, eyeRotation);
                else
                {
                    foreach (var draw in _draws)
                    {
                        if (!draw.InView)
                            continue;

                        worldHandle.SetTransform(draw.LayerToWorldMatrix * bloomMatrix);
                        worldHandle.DrawTextureRect(draw.Texture, draw.BloomBox, modulate: draw.Color);
                    }
                }

                worldHandle.UseShader(null);
            }, new Color(0f, 0f, 0f, 0f)); // not Color.Transparent, which is white at zero alpha
    }

    /// <summary>
    ///     Draws <see cref="_emissionSprites"/> in order, every layer as the engine draws it: an in-view emitter's
    ///         glowing layers in the colour they emit, every other layer black, so a sprite drawn over a glow removes it
    ///         where it covers it, as it covers the emitter on screen.
    /// </summary>
    /// <remarks>
    ///     Layer shaders are ignored: a displacement or similar moves a pixel or two, which the blur loses.
    /// </remarks>
    private void DrawEmissionMap(DrawingHandleWorld worldHandle, Matrix3x2 worldToTargetMatrix, Angle eyeRotation)
    {
        foreach (var emissionSprite in _emissionSprites)
        {
            var spriteComponent = emissionSprite.Sprite;

            // AllLayers is the sprite's own List<Layer>; indexing it avoids boxing an enumerator per sprite, per frame.
            if (spriteComponent.AllLayers is not IReadOnlyList<ISpriteLayer> spriteLayers)
                continue;

            var spriteToTargetMatrix = KsSpriteLayerDraw.GetSpriteMatrix(spriteComponent,
                    emissionSprite.WorldPosition,
                    emissionSprite.WorldRotation,
                    eyeRotation,
                    out var angle)
                * worldToTargetMatrix;

            // Only an emitter that is in view glows; one gathered only for covering another is drawn black, like any sprite.
            _emittingLayers.Clear();
            if (emissionSprite.IsEmitter
                && _inViewEmitterUids.Contains(emissionSprite.Uid)
                && _emissiveQuery.TryComp(emissionSprite.Uid, out var emissiveComponent))
            {
                foreach (var layerId in emissiveComponent.Layers)
                {
                    if (!TryGetEmissiveLayer((emissionSprite.Uid, spriteComponent), layerId, out var emissiveLayer))
                        continue;

                    emissiveComponent.LayerParams.TryGetValue(layerId, out var layerParams);
                    _emittingLayers.Add((emissiveLayer, GetEmittedColor(spriteComponent, emissiveLayer, layerParams)));
                }
            }

            for (var i = 0; i < spriteLayers.Count; i++)
            {
                if (spriteLayers[i] is not SpriteComponent.Layer layer || !KsSpriteLayerDraw.IsDrawn(layer))
                    continue;

                // Black over transparent black takes away exactly the glow it covers, as much as the layer is opaque.
                var color = new Color(0f, 0f, 0f, spriteComponent.Color.A * layer.Color.A);
                foreach (var (emittingLayer, emittedColor) in _emittingLayers)
                {
                    if (!ReferenceEquals(emittingLayer, layer))
                        continue;

                    color = emittedColor;
                    break;
                }

                var texture = KsSpriteLayerDraw.GetLayerTexture(_spriteSystem, spriteComponent, layer, angle, out var layerMatrix);
                var textureSize = texture.Size / (float)EyeManager.PixelsPerMeter;

                worldHandle.SetTransform(layerMatrix * spriteToTargetMatrix);
                worldHandle.DrawTextureRect(texture, Box2.CenteredAround(Vector2.Zero, textureSize), modulate: color);
            }
        }
    }

    /// <summary>
    ///     An emissive layer by its key in <see cref="EmissiveLayersComponent.Layers"/>, a map key or an <c>enum.</c> key.
    /// </summary>
    private bool TryGetEmissiveLayer(Entity<SpriteComponent?> spriteEntity,
        string layerId,
        [NotNullWhen(true)] out SpriteComponent.Layer? layer)
    {
        var layerEnumKey = KsEnumHelpers.ParseKey(layerId, out var isKeyEnum, _reflectionManager);
        return isKeyEnum
            ? _spriteSystem.TryGetLayer(spriteEntity, layerEnumKey!, out layer, false)
            : _spriteSystem.TryGetLayer(spriteEntity, layerId, out layer, false);
    }

    /// <summary>
    ///     The colour drawn is the colour emitted, so scaling it dims this layer's glow alone.
    /// </summary>
    private static Color GetEmittedColor(SpriteComponent spriteComponent,
        SpriteComponent.Layer layer,
        EmissiveLayerParams? layerParams)
    {
        var color = spriteComponent.Color * layer.Color;
        if (layerParams is { Brightness: var brightness } && brightness != 1f)
            color = new Color(color.R * brightness, color.G * brightness, color.B * brightness, color.A);

        return color;
    }

    private CachedResources GetResources(IClydeViewport viewport)
    {
        var cache = Content.Client._KS14.ZLevel.KsZLevelRenderPass.LowerLevel ? _lowerLevelResources : _resources;
        return cache.GetForViewport(viewport, static _ => new CachedResources());
    }

    /// <summary>
    ///     This pass's emissive glow for a viewport, for <see cref="KsEmissiveBloomOverlay"/>, once. False if nothing
    ///         glowed, or lighting wasn't rendered this pass.
    /// </summary>
    public bool TryGetGlow(IClydeViewport viewport,
        [NotNullWhen(true)] out IRenderTexture? target,
        [NotNullWhen(true)] out IRenderTexture? blurBuffer,
        out UIBox2i subRegion)
    {
        var resources = GetResources(viewport);
        target = resources.Target;
        blurBuffer = resources.BlurBuffer;
        subRegion = resources.SubRegion;

        // Taken, not just read: this overlay only runs while lighting is rendered, so with lighting off nothing would
        //      reset it, and the last glow would stay on screen.
        var drawn = resources.Drawn;
        resources.Drawn = false;
        return drawn && target != null && blurBuffer != null;
    }

    public sealed class CachedResources : IDisposable
    {
        /// <summary>
        ///     The glow, in the enlarged light target's frame.
        /// </summary>
        public IRenderTexture? Target;

        /// <summary>
        ///     Scratch for blurring <see cref="Target"/>.
        /// </summary>
        public IRenderTexture? BlurBuffer;

        /// <summary>
        ///     The part of <see cref="Target"/>, in pixels, that the viewport covers.
        /// </summary>
        public UIBox2i SubRegion;

        public bool Drawn;

        public void Dispose()
        {
            Target?.Dispose();
            BlurBuffer?.Dispose();
        }
    }

    private ShaderInstance GetShader(float intensity)
    {
        // GetValueRefOrAddDefault isnt sandboxed so GEG
        if (!_shadersByIntensity.TryGetValue(intensity, out var shader))
        {
            shader = _prototypeManager.Index(Shader).InstanceUnique();
            shader.SetParameter("bloom_intensity", intensity);
            _shadersByIntensity[intensity] = shader;
        }

        return shader;
    }

    protected override void DisposeBehavior()
    {
        foreach (var shader in _shadersByIntensity.Values)
            shader.Dispose();

        _shadersByIntensity.Clear();
        _resources.Dispose();
        _lowerLevelResources.Dispose();
        base.DisposeBehavior();
    }
}
