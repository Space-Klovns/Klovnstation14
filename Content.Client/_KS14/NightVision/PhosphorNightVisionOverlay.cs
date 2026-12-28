using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.OverlayZIndex;
using Content.Client._KS14.Portal;
using Content.Client._KS14.ZLevel;
using Content.Shared._KS14.NightVision;
using Content.Shared.MouseRotator;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.NightVision;

/// <summary>
///     Draws the local viewer's night vision, as <see cref="PhosphorNightVisionSystem"/> has it: light added to the
///         whole scene (and to anything glowing, <see cref="PhosphorNightVisionGlowComponent"/>) before lighting, then
///         the phosphor shader over the screen, and the put-on and take-off animations.
/// </summary>
public sealed partial class PhosphorNightVisionOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> NightVisionShaderId = "PhosphorNightVision";
    private static readonly ProtoId<ShaderPrototype> FlatShaderId = "KsFlatColour";

    /// <summary>
    ///     Brightness multiplier at the moment of a flash; it falls off over the flash's duration times
    ///         <see cref="FlashDurationMultiplier"/>.
    /// </summary>
    private const float FlashBrightnessMultiplier = 1500f;

    private const float FlashDurationMultiplier = 3f;

    /// <summary>
    ///     Where the night vision's fake light is added.
    /// </summary>
    public const OverlaySpace LightSpace = OverlaySpace.BeforeLighting;

    /// <summary>
    ///     Where the phosphor shader is applied.
    /// </summary>
    public const OverlaySpace ShaderSpace = OverlaySpace.WorldSpaceBelowFOV;

    /// <summary>
    ///     See <see cref="WorldSpaceBelowFovZIndex.PhosphorNightVision"/> for why it sits where it does.
    /// </summary>
    public static readonly int ContentZIndex = WorldSpaceBelowFovZIndex.PhosphorNightVision.ToZIndex();

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private PhosphorNightVisionSystem _nightVisionSystem = default!;
    [Dependency] private EntityQuery<EyeComponent> _eyeQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _transformQuery = default!;
    [Dependency] private EntityQuery<PhosphorNightVisionRecipientComponent> _recipientQuery = default!;
    [Dependency] private EntityQuery<MouseRotatorComponent> _mouseRotatorQuery = default!;

    private ShaderInstance _nightVisionShader = default!;
    private ShaderPrototype _flatShaderPrototype = default!;

    /// <summary>
    ///     One flat-colour shader per glowing entity drawn in a frame: a parameter set on a shared one would apply to
    ///         every draw in the batch.
    /// </summary>
    private readonly List<ShaderInstance> _flatShaders = [];

    // Scratch: what glows in the pass being drawn.
    private readonly List<(Entity<SpriteComponent, TransformComponent> Entity, float Intensity)> _glows = [];

    /// <summary>
    ///     What the pass being drawn gets. Set by <see cref="BeforeDraw"/> for the <see cref="Draw"/> right after it.
    /// </summary>
    private PhosphorNightVisionPass _pass;

    public override OverlaySpace Space => LightSpace | ShaderSpace;

    public override bool RequestScreenTexture => true;

    public PhosphorNightVisionOverlay()
    {
        ZIndex = ContentZIndex;
    }

    public void Initialise()
    {
        _nightVisionShader = _prototypeManager.Index(NightVisionShaderId).InstanceUnique();
        _flatShaderPrototype = _prototypeManager.Index(FlatShaderId);
    }

    /// <summary>
    ///     Draws nothing while the night vision is off or this view isn't the viewer's, which also spares the screen copy.
    ///         Not into portal views either, which are drawn through the viewer's eye, nor into a capture of a level's
    ///         light: the light added here is not light that falls to the level below, which has it added itself.
    /// </summary>
    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (KsPortalRenderSystem.PassActive || KsZLevelRenderPass.Capture)
            return false;

        _pass = _nightVisionSystem.GetPass(args.Space, KsZLevelRenderPass.ViewEye ?? args.Viewport.Eye, args.MapId, _gameTiming.CurTime, overheadGap: KsZLevelRenderPass.OverheadGap);
        return _pass != PhosphorNightVisionPass.None;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        var curTime = _gameTiming.CurTime;
        switch (_pass)
        {
            case PhosphorNightVisionPass.Light:
                DrawLight(args, curTime);
                break;

            case PhosphorNightVisionPass.Image:
                DrawNightVision(args, curTime);
                break;

            case PhosphorNightVisionPass.Wipe:
                DrawWipe(args, _nightVisionSystem.GetAnimationFraction(curTime));
                break;
        }
    }

    /// <summary>
    ///     Works out which entities glow on a map, and how strongly: not those inside a container.
    /// </summary>
    /// <returns>A list reused by the next call.</returns>
    public IReadOnlyList<(Entity<SpriteComponent, TransformComponent> Entity, float Intensity)> GatherGlows(MapId mapId, TimeSpan curTime)
    {
        _glows.Clear();

        var enumerator = _entityManager.KsEntitiesOnMap<PhosphorNightVisionGlowComponent>(mapId);
        while (enumerator.MoveNext(out var glowUid, out var glowComponent, out var transformComponent))
        {
            if (glowComponent.StartTime is not { } startTime || curTime < startTime)
                continue;

            var elapsed = curTime - startTime;
            if (elapsed > glowComponent.Duration)
                continue;

            // Not inside a container.
            if (transformComponent.ParentUid != transformComponent.GridUid &&
                transformComponent.ParentUid != transformComponent.MapUid)
                continue;

            if (!_spriteQuery.TryComp(glowUid, out var spriteComponent))
                continue;

            _glows.Add(((glowUid, spriteComponent, transformComponent), glowComponent.Scale * (float)(1d - elapsed / glowComponent.Duration)));
        }

        return _glows;
    }

    /// <summary>
    ///     Adds light to the scene, so that something is seen even in complete darkness, and to glowing entities.
    /// </summary>
    private void DrawLight(in OverlayDrawArgs args, TimeSpan curTime)
    {
        var handle = args.WorldHandle;
        var lightingColor = GetLightingColor(_nightVisionSystem.GetImageStrength(curTime));

        handle.DrawRect(args.WorldBounds, lightingColor);

        GatherGlows(args.MapId, curTime);
        for (var i = 0; i < _glows.Count; i++)
        {
            var (glowEntity, intensity) = _glows[i];
            if (i >= _flatShaders.Count)
                _flatShaders.Add(_flatShaderPrototype.InstanceUnique());

            var flatShader = _flatShaders[i];
            handle.UseShader(flatShader);
            flatShader.SetParameter("FLAT", lightingColor.RGBA * intensity);

            var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(glowEntity.Comp2);
            _spriteSystem.RenderSprite((glowEntity.Owner, glowEntity.Comp1), handle, args.Viewport.Eye!.Rotation, worldRotation, worldPosition);
        }

        handle.UseShader(null);
    }

    /// <summary>
    ///     The light added to the scene: less of it while the image fades, so that the scene under it is its own again
    ///         by the time the image is gone.
    /// </summary>
    private Color GetLightingColor(float imageStrength)
    {
        var lightingColor = _nightVisionSystem.Settings.LightingColor;
        return lightingColor.WithAlpha(lightingColor.A * imageStrength);
    }

    /// <summary>
    ///     The put-on or take-off wipe over the plain scene, while the night vision image isn't shown.
    /// </summary>
    private void DrawWipe(in OverlayDrawArgs args, float animationFraction)
    {
        var handle = args.WorldHandle;
        _nightVisionShader.SetParameter("SCREEN_TEXTURE", ScreenTexture!);
        _nightVisionShader.SetParameter("TIME_FRACTION", animationFraction);

        handle.UseShader(_nightVisionShader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }

    /// <summary>
    ///     The night vision image, in its view cone, with the wipe over it, or fading, while animating.
    /// </summary>
    private void DrawNightVision(in OverlayDrawArgs args, TimeSpan curTime)
    {
        if (_playerManager.LocalEntity is not { } viewerUid)
            return;

        var eyeComponent = _eyeQuery.GetComponent(viewerUid);
        var transformComponent = _transformQuery.GetComponent(viewerUid);

        var handle = args.WorldHandle;
        var settings = _nightVisionSystem.Settings;
        var imageStrength = _nightVisionSystem.GetImageStrength(curTime);
        var wipes = settings.Animation == PhosphorNightVisionAnimation.Wipe;
        var viewAngle = GetFacing((viewerUid, transformComponent)) + eyeComponent.Rotation + Angle.FromDegrees(180);

        // The viewer's position in the target's pixels, for the cone's origin. WorldToLocal is from the top-left; the
        //      shader's fragment coordinates are from the bottom-left.
        var viewerLocal = args.Viewport.WorldToLocal(_transformSystem.GetWorldPosition(transformComponent));

        _nightVisionShader.SetParameter("SCREEN_TEXTURE", ScreenTexture!);
        _nightVisionShader.SetParameter("BASE_COLOR", settings.PhosphorColor.RGBA);
        _nightVisionShader.SetParameter("AMPLIFICATION", settings.Amplification);
        _nightVisionShader.SetParameter("IS_CONE", settings.IsCone);
        _nightVisionShader.SetParameter("CONE_ANGLE", settings.ConeAngle);
        _nightVisionShader.SetParameter("CONE_FEATHER", settings.ConeFeather);
        _nightVisionShader.SetParameter("CONE_DISTANCE", settings.ConeDistance);
        _nightVisionShader.SetParameter("CONE_DISTANCE_FEATHER", settings.ConeDistanceFeather);
        _nightVisionShader.SetParameter("VIEW_ANGLE", (float)viewAngle.Theta);
        _nightVisionShader.SetParameter("ADDED_LIGHT_COLOR", GetLightingColor(imageStrength).RGBA);
        _nightVisionShader.SetParameter("BRIGHTNESS_MUL", GetFlashMultiplier(viewerUid, curTime));
        _nightVisionShader.SetParameter("TIME_FRACTION", wipes ? _nightVisionSystem.GetAnimationFraction(curTime) : 0f); // 0 is no wipe
        _nightVisionShader.SetParameter("IMAGE_STRENGTH", imageStrength);
        _nightVisionShader.SetParameter("ZOOM", args.Viewport.Eye!.Zoom); // not the viewer's own: a stand-in eye is scaled by depth
        _nightVisionShader.SetParameter("PLAYER_POSITION", new Vector2(viewerLocal.X, args.Viewport.Size.Y - viewerLocal.Y));

        // The offset is how far apart (in pixels) the blur's samples are: further blurs more, but loses information
        //      and shows artefacts.
        _nightVisionShader.SetParameter("BLUR_OFFSET", [0.0f, 1.3846153846f, 3.2307692308f]);

        // Weighting the outer samples more blurs more, with artefacts as well. weight[0] + 2*weight[1] + 2*weight[2]
        //      must be one; 1, 0, 0 turns the blur off.
        _nightVisionShader.SetParameter("BLUR_WEIGHT", [0.2270270270f, 0.3162162162f, 0.0702702703f]);

        handle.UseShader(_nightVisionShader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }

    /// <summary>
    ///     Which way the viewer looks: towards the mouse if they turn to it, or else the way they face.
    /// </summary>
    private Angle GetFacing(Entity<TransformComponent> viewer)
    {
        if (_mouseRotatorQuery.HasComp(viewer.Owner))
        {
            var mousePosition = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);
            if (mousePosition.MapId != MapId.Nullspace)
            {
                var towardsMouse = mousePosition.Position - _transformSystem.GetMapCoordinates(viewer.Owner).Position;
                return towardsMouse.ToAngle() + Angle.FromDegrees(90);
            }
        }

        return _transformSystem.GetWorldRotation(viewer.Comp);
    }

    /// <summary>
    ///     How much a recent flash brightens the image, 1 for not at all. Only worn night vision is flashed: a source on
    ///         the viewer itself gives them no <see cref="PhosphorNightVisionRecipientComponent"/>.
    /// </summary>
    private float GetFlashMultiplier(EntityUid viewerUid, TimeSpan curTime)
    {
        if (!_recipientQuery.TryComp(viewerUid, out var recipientComponent)
            || recipientComponent.LastFlashTime is not { } lastFlashTime
            || lastFlashTime > curTime)
            return 1f;

        var remaining = 1f - (float)((curTime - lastFlashTime).TotalSeconds /
                                     (recipientComponent.LastFlashDuration.TotalSeconds * FlashDurationMultiplier));
        return remaining < 0f ? 1f : remaining * FlashBrightnessMultiplier;
    }

    protected override void DisposeBehavior()
    {
        _nightVisionShader.Dispose();
        foreach (var flatShader in _flatShaders)
            flatShader.Dispose();

        _flatShaders.Clear();
        base.DisposeBehavior();
    }
}
