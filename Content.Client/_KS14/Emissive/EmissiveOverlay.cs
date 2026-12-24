using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.Light;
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
using Robust.Shared.Timing;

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
    [Dependency] private IGameTiming _timing = default!;

    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private KsEmissiveSightSystem _sightSystem = default!;
    [Dependency] private KsEmissiveOcclusionSystem _occlusionSystem = default!;
    [Dependency] private KsAmbientOcclusionCasterSystem _ambientOcclusionCasterSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<EmissiveTreeComponent> _emissiveTreeQuery = default!;
    [Dependency] private EntityQuery<EmissiveLayersComponent> _emissiveQuery = default!;
    [Dependency] private EntityQuery<KsEmissiveCacheComponent> _cacheQuery = default!;
    [Dependency] private EntityQuery<OccluderTreeComponent> _occluderTreeQuery = default!;

    private List<ComponentTreeEntry<EmissiveLayersComponent>> _entities = []; // not readonly: the tree query takes it by ref

    /// <summary>
    ///     One shader per intensity, since the intensity is a parameter and a parameter needs its own instance. Shared by
    ///         every entity with that intensity, so their draws batch together instead of each breaking the batch.
    /// </summary>
    private readonly Dictionary<float, ShaderInstance> _shadersByIntensity = [];
    private List<Entity<MapGridComponent>> _grids = [];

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

    // Scratch for the emission map: where glow has been drawn into the bloom target so far.
    private readonly List<Box2> _glowBounds = [];

    // The render target callbacks and what they read, held here so no closure is allocated every frame.
    private readonly Action _drawLightTarget;
    private readonly Action _drawBloomTarget;
    private DrawingHandleWorld _worldHandle = default!;
    private Matrix3x2 _lightMatrix;
    private Matrix3x2 _bloomMatrix;
    private Angle _eyeRotation;
    private bool _occludeBloom;
    private bool _maskBloom;

    public static readonly int ContentZIndex = BeforeLightingZIndex.Emissive.ToZIndex();

    public EmissiveOverlay()
    {
        ZIndex = ContentZIndex;
        _drawLightTarget = DrawLightTarget;
        _drawBloomTarget = DrawBloomTarget;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye == null)
            return false;

        return true;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var mapId = args.MapId;
        var worldHandle = args.WorldHandle;

        var lightOverlay = _overlay.GetOverlay<BeforeLightTargetOverlay>();
        var bounds = lightOverlay.EnlargedBounds;
        var lightTarget = lightOverlay.GetCachedForViewport(args.Viewport).EnlargedLightTarget;

        var viewport = args.Viewport;
        var resources = GetResources(viewport);
        resources.Drawn = false;

        _grids.Clear();
        _mapSystem.FindGridsIntersecting(mapId, bounds, ref _grids, approx: true);

        if (_grids.Count == 0)
            return;

        var lightScale = viewport.LightRenderTarget.Size / (Vector2)viewport.Size;
        var scale = viewport.RenderScale / (Vector2.One / lightScale);

        var eyeRotation = args.Viewport.Eye?.Rotation ?? new();

        // Only bloom is hidden by walls, and only when it's drawn and the eye has FOV to match.
        var bloomActive = OverlayManager.TryGetOverlay<KsEmissiveBloomOverlay>(out var bloomOverlay) && bloomOverlay.Active;
        var cullBloom = viewport.Eye!.DrawFov && bloomActive;

        // Whatever is drawn over an emitter covers its bloom too, by drawing it black into the bloom target in sprite
        //      order. Not on a lower z-level: at a quarter of the resolution, scaled down, the difference can't be seen.
        var occludeBloom = bloomActive
            && bloomOverlay!.Occlusion
            && !Content.Client._KS14.ZLevel.KsZLevelRenderPass.LowerLevel;
        _inViewEmitterUids.Clear();
        _emissionSprites.Clear();

        // The query and every layer's maths run once, into a list of draws, which is then replayed: into the light
        //      target enlarged by the glow radius, which lights the floor around it, and, for KsEmissiveBloomOverlay,
        //      into the bloom target at the sprite's own size. The enlarged quads can't be the bloom: added over the
        //      lit world, they'd wash it out.
        _draws.Clear();
        var now = _timing.RealTime;
        var occluderStamp = 0;
        _maskBloom = false;
        if (cullBloom)
        {
            occluderStamp = GetOccluderStamp(_grids);
            _sightSystem.Begin(new MapCoordinates(viewport.Eye.Position.Position, mapId), bounds.CalcBoundingBox());
        }

        using (_prof.Group("Emissive gather"))
        {
            foreach (var grid in _grids)
            {
                var gridInvMatrix = _transformSystem.GetInvWorldMatrix(grid);
                var localBounds = gridInvMatrix.TransformBox(bounds);

                // The grid's own tree of emissives, rather than every entity in view filtered for the component.
                if (!_emissiveTreeQuery.TryComp(grid.Owner, out var treeComponent))
                    continue;

                _entities.Clear();
                treeComponent.Tree.QueryAabb(ref _entities,
                    static (ref List<ComponentTreeEntry<EmissiveLayersComponent>> entities, in ComponentTreeEntry<EmissiveLayersComponent> entry) =>
                    {
                        entities.Add(entry);
                        return true;
                    },
                    localBounds,
                    approx: true);

                if (_entities.Count == 0)
                    continue;

                var gridWorldMatrix = _transformSystem.GetWorldMatrix(grid.Owner);

                var localEyeRotation = eyeRotation - gridInvMatrix.Rotation();
                var localEyePosition = Vector2.Transform(viewport.Eye.Position.Position, gridInvMatrix);
                _inViewEmitters.Clear();

                foreach (var entry in _entities)
                {
                    var spriteComponent = _spriteQuery.GetComponent(entry.Uid);
                    if (!spriteComponent.Visible || !_cacheQuery.TryComp(entry.Uid, out var cacheComponent))
                        continue;

                    UpdateLayers(entry, spriteComponent, cacheComponent, localEyeRotation, now);
                    if (cacheComponent.Layers.Count == 0) // nothing lit up: no ray either
                        continue;

                    // A halo is blurred in screen space, so it would spread past a wall onto its near side. Bloom only
                    //      what the eye can see: an emitter that is wholly hidden is left out here, and the hidden part
                    //      of one that isn't is masked before the blur.
                    var inView = true;
                    if (cullBloom)
                    {
                        var visibility = UpdateSight(entry, cacheComponent, localEyePosition, gridWorldMatrix, occluderStamp, now);
                        inView = visibility != KsEmissiveVisibility.Hidden;
                        _maskBloom |= visibility == KsEmissiveVisibility.Partial;
                    }

                    foreach (var layer in cacheComponent.Layers)
                    {
                        _draws.Add(new EmissiveDraw(layer.LightToGridMatrix * gridWorldMatrix,
                            occludeBloom ? default : layer.LayerToGridMatrix * gridWorldMatrix, // the emission map has its own
                            layer.Texture,
                            layer.LightBox,
                            layer.BloomBox,
                            layer.Color,
                            layer.Shader,
                            inView));
                    }

                    if (occludeBloom && inView)
                    {
                        _inViewEmitters.Add(entry);
                        _inViewEmitterUids.Add(entry.Uid);
                    }
                }

                if (_inViewEmitters.Count > 0)
                {
                    using var _ = _prof.Group("Emissive occluders");
                    _occlusionSystem.GatherEmissionSprites(_emissionSprites, grid, _inViewEmitters, eyeRotation);
                }
            }
        }

        if (_draws.Count == 0)
            return;

        _worldHandle = worldHandle;
        _lightMatrix = lightTarget.GetWorldToLocalMatrix(viewport.Eye!, scale);
        worldHandle.RenderInRenderTarget(lightTarget, _drawLightTarget, null);

        if (!bloomActive)
            return;

        // The light target's frame, at its size or, on a lower z-level, a fraction of it. Made only once bloom is on.
        var divisor = Content.Client._KS14.ZLevel.KsZLevelRenderPass.LowerLevel ? LowerLevelBloomDivisor : 1;
        var targetSize = Vector2i.ComponentMax(lightTarget.Size / divisor, Vector2i.One);
        if (resources.Target?.Size != targetSize)
        {
            resources.Target?.Dispose();
            resources.BlurBuffer?.Dispose();
            var format = new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb);
            var sampling = new Robust.Shared.Graphics.TextureSampleParameters { Filter = true }; // the blur's taps are between texels
            resources.Target = _clyde.CreateRenderTarget(targetSize, format, sampling, "emissive-target");
            resources.BlurBuffer = _clyde.CreateRenderTarget(targetSize, format, sampling, "emissive-blur-target");
        }

        var target = resources.Target;
        _bloomMatrix = target.GetWorldToLocalMatrix(viewport.Eye!, scale / divisor);
        _eyeRotation = eyeRotation;
        _occludeBloom = occludeBloom;

        // The part of the target the viewport covers: the light target's skirt is cropped off, as AfterLightTargetOverlay does.
        var viewportLightSize = viewport.LightRenderTarget.Size / divisor;
        var halfDiff = (targetSize - viewportLightSize) / 2;
        resources.SubRegion = new UIBox2i(halfDiff.X, halfDiff.Y, viewportLightSize.X + halfDiff.X, viewportLightSize.Y + halfDiff.Y);

        resources.Drawn = true;
        using var bloomGroup = _prof.Group("Emissive bloom draw");
        worldHandle.RenderInRenderTarget(target, _drawBloomTarget, new Color(0f, 0f, 0f, 0f)); // not Color.Transparent, which is white at zero alpha
    }

    private void DrawLightTarget()
    {
        ShaderInstance? currentShader = null;
        foreach (var draw in _draws)
        {
            if (draw.Shader != currentShader)
            {
                _worldHandle.UseShader(draw.Shader);
                currentShader = draw.Shader;
            }

            _worldHandle.SetTransform(draw.LightToWorldMatrix * _lightMatrix);
            _worldHandle.DrawTextureRect(draw.Texture, draw.LightBox, modulate: draw.Color);
        }

        _worldHandle.UseShader(null);
    }

    private void DrawBloomTarget()
    {
        // Unlit, so it's the layer's own colour. Blended over black, that's colour times alpha, so transparent pixels
        //      add nothing to the blur. The bloom overlay blurs it and adds it on.
        _worldHandle.UseShader(_prototypeManager.Index(SpriteSystem.UnshadedId).Instance());
        if (_occludeBloom)
            DrawEmissionMap(_worldHandle, _bloomMatrix, _eyeRotation);
        else
        {
            foreach (var draw in _draws)
            {
                if (!draw.InView)
                    continue;

                _worldHandle.SetTransform(draw.LayerToWorldMatrix * _bloomMatrix);
                _worldHandle.DrawTextureRect(draw.Texture, draw.BloomBox, modulate: draw.Color);
            }
        }

        // Black over what the walls hide, so only the pixels the eye sees feed the blur.
        if (_maskBloom)
        {
            _worldHandle.SetTransform(_bloomMatrix);
            _worldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _sightSystem.GetMask(), Color.Black);
        }

        _worldHandle.UseShader(null);
    }

    /// <summary>
    ///     Draws <see cref="_emissionSprites"/> in order, every layer as the engine draws it: an in-view emitter's
    ///         glowing layers in the colour they emit, every other layer black, so a sprite drawn over a glow removes it
    ///         where it covers it, as it covers the emitter on screen.
    /// </summary>
    /// <remarks>
    ///     Layer shaders are ignored: a displacement or similar moves a pixel or two, which the blur loses.
    ///
    ///     The target starts black, so a black layer only matters over a glow drawn before it: the others are skipped.
    ///         Only the target's colour is read, never its alpha.
    /// </remarks>
    private void DrawEmissionMap(DrawingHandleWorld worldHandle, Matrix3x2 worldToTargetMatrix, Angle eyeRotation)
    {
        _glowBounds.Clear();
        foreach (var emissionSprite in _emissionSprites)
        {
            var spriteComponent = emissionSprite.Sprite;

            // AllLayers is the sprite's own List<Layer>; indexing it avoids boxing an enumerator per sprite, per frame.
            if (spriteComponent.AllLayers is not IReadOnlyList<ISpriteLayer> spriteLayers)
                continue;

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

            var coversGlow = false;
            foreach (var glowBounds in _glowBounds)
            {
                if (!glowBounds.Intersects(emissionSprite.WorldBounds))
                    continue;

                coversGlow = true;
                break;
            }

            if (!coversGlow && _emittingLayers.Count == 0)
                continue;

            var spriteToTargetMatrix = KsSpriteLayerDraw.GetSpriteMatrix(spriteComponent,
                    emissionSprite.WorldPosition,
                    emissionSprite.WorldRotation,
                    eyeRotation,
                    out var angle)
                * worldToTargetMatrix;

            var drewGlow = false;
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
                    drewGlow = true;
                    break;
                }

                // Black over black changes nothing: no glow under it, from earlier sprites or this one.
                if (!coversGlow && !drewGlow)
                    continue;

                var texture = KsSpriteLayerDraw.GetLayerTexture(_spriteSystem, spriteComponent, layer, angle, out var layerMatrix);
                var textureSize = texture.Size / (float)EyeManager.PixelsPerMeter;

                worldHandle.SetTransform(layerMatrix * spriteToTargetMatrix);
                worldHandle.DrawTextureRect(texture, Box2.CenteredAround(Vector2.Zero, textureSize), modulate: color);
            }

            if (drewGlow)
                _glowBounds.Add(emissionSprite.WorldBounds);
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

    private readonly record struct EmissiveDraw(
        Matrix3x2 LightToWorldMatrix,
        Matrix3x2 LayerToWorldMatrix,
        Texture Texture,
        Box2 LightBox,
        Box2 BloomBox,
        Color Color,
        ShaderInstance Shader,
        bool InView);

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
