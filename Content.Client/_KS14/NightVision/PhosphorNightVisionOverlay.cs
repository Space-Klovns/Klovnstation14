using System.Numerics;
using Content.Client._KS14.OverlayZIndex;
using Content.Client._KS14.Portal;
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
///         the phosphor shader over the screen, and the put-on and take-off wipes.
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
    ///     Draws nothing while the night vision is off, which also spares the screen copy. Not drawn into portal
    ///         views either: it is about the viewer.
    /// </summary>
    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        return _nightVisionSystem.Phase != PhosphorNightVisionPhase.Off && !KsPortalRenderSystem.PassActive;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        var curTime = _gameTiming.CurTime;
        var animationFraction = _nightVisionSystem.GetAnimationFraction(curTime);
        var showsNightVision = animationFraction is >= -0.5f and < 0.5f;

        switch (args.Space)
        {
            case LightSpace:
                if (showsNightVision)
                    DrawLight(args, curTime);
                break;

            case ShaderSpace:
                if (showsNightVision && TryGetViewer(args.Viewport, out var viewer))
                    DrawNightVision(args, viewer, curTime);
                else if (animationFraction is not (1f or -1f))
                    DrawWipe(args, animationFraction);
                break;
        }
    }

    /// <summary>
    ///     The local viewer, if the viewport looks through their eye and they see through night vision.
    /// </summary>
    private bool TryGetViewer(IClydeViewport viewport, out Entity<EyeComponent, PhosphorNightVisionRecipientComponent, TransformComponent> viewer)
    {
        viewer = default;
        if (_playerManager.LocalEntity is not { } viewerUid
            || !_eyeQuery.TryComp(viewerUid, out var eyeComponent)
            || eyeComponent.Eye != viewport.Eye
            || !_recipientQuery.TryComp(viewerUid, out var recipientComponent))
        {
            return false;
        }

        viewer = (viewerUid, eyeComponent, recipientComponent, _transformQuery.GetComponent(viewerUid));
        return true;
    }

    /// <summary>
    ///     Adds light to the scene, so that something is seen even in complete darkness, and to glowing entities.
    /// </summary>
    private void DrawLight(in OverlayDrawArgs args, TimeSpan curTime)
    {
        var handle = args.WorldHandle;
        var lightingColor = _nightVisionSystem.Settings.LightingColor;

        handle.DrawRect(args.WorldBounds, lightingColor);

        var glowIndex = 0;
        var enumerator = _entityManager.EntityQueryEnumerator<PhosphorNightVisionGlowComponent, SpriteComponent, TransformComponent>();
        while (enumerator.MoveNext(out var glowUid, out var glowComponent, out var spriteComponent, out var transformComponent))
        {
            // Not inside a container.
            if (transformComponent.ParentUid != transformComponent.GridUid &&
                transformComponent.ParentUid != transformComponent.MapUid)
                continue;

            if (curTime < glowComponent.StartTime)
                continue;

            var elapsed = curTime - glowComponent.StartTime;
            if (elapsed > glowComponent.Duration)
                continue;

            if (glowIndex >= _flatShaders.Count)
                _flatShaders.Add(_flatShaderPrototype.InstanceUnique());

            var flatShader = _flatShaders[glowIndex++];
            var intensity = glowComponent.Scale * (float)(1d - elapsed / glowComponent.Duration);

            handle.UseShader(flatShader);
            flatShader.SetParameter("FLAT", lightingColor.RGBA * intensity);

            var (worldPosition, worldRotation) = _transformSystem.GetWorldPositionRotation(transformComponent);
            _spriteSystem.RenderSprite((glowUid, spriteComponent), handle, args.Viewport.Eye!.Rotation, worldRotation, worldPosition);
        }

        handle.UseShader(null);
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
    ///     The night vision image, in its view cone, with the wipe over it while animating.
    /// </summary>
    private void DrawNightVision(
        in OverlayDrawArgs args,
        Entity<EyeComponent, PhosphorNightVisionRecipientComponent, TransformComponent> viewer,
        TimeSpan curTime)
    {
        var handle = args.WorldHandle;
        var settings = _nightVisionSystem.Settings;
        var (_, eyeComponent, recipientComponent, transformComponent) = viewer;

        var facing = _transformSystem.GetWorldRotation(transformComponent);
        if (_mouseRotatorQuery.HasComp(viewer.Owner))
        {
            var mousePosition = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);
            if (mousePosition.MapId != MapId.Nullspace)
            {
                var towardsMouse = mousePosition.Position - _transformSystem.GetMapCoordinates(viewer.Owner).Position;
                facing = towardsMouse.ToAngle() + Angle.FromDegrees(90);
            }
        }

        var viewAngle = facing + eyeComponent.Rotation + Angle.FromDegrees(180);

        var brightnessMultiplier = 1f;
        if (recipientComponent.LastFlashTime is { } lastFlashTime && lastFlashTime <= curTime)
        {
            brightnessMultiplier = 1f - (float)((curTime - lastFlashTime).TotalSeconds /
                                                (recipientComponent.LastFlashDuration.TotalSeconds * FlashDurationMultiplier));
            brightnessMultiplier = brightnessMultiplier < 0f ? 1f : brightnessMultiplier * FlashBrightnessMultiplier;
        }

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
        _nightVisionShader.SetParameter("ADDED_LIGHT_COLOR", settings.LightingColor.RGBA);
        _nightVisionShader.SetParameter("BRIGHTNESS_MUL", brightnessMultiplier);
        _nightVisionShader.SetParameter("TIME_FRACTION", _nightVisionSystem.GetAnimationFraction(curTime));
        _nightVisionShader.SetParameter("ZOOM", eyeComponent.Zoom);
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

    protected override void DisposeBehavior()
    {
        _nightVisionShader.Dispose();
        foreach (var flatShader in _flatShaders)
            flatShader.Dispose();

        _flatShaders.Clear();
        base.DisposeBehavior();
    }
}
