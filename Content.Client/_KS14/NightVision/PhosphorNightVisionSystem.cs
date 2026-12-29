using Content.Client._KS14.Graphics;
using Content.Shared._KS14.IoC;
using Content.Shared._KS14.NightVision;
using Content.Shared.GameTicking;
using Robust.Client.Audio;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._KS14.NightVision;

/// <summary>
///     What the local viewer's night vision is doing.
/// </summary>
public enum PhosphorNightVisionPhase : byte
{
    /// <summary>
    ///     Not switched on, and not animating.
    /// </summary>
    Off,

    /// <summary>
    ///     Switched on, with the put-on animation (<see cref="PhosphorNightVisionAnimation"/>) playing.
    /// </summary>
    PuttingOn,

    /// <summary>
    ///     Switched on, and the put-on animation has finished: the effect is working.
    /// </summary>
    On,

    /// <summary>
    ///     Switched off, with the take-off animation playing.
    /// </summary>
    TakingOff,
}

/// <summary>
///     What night vision draws into one render pass of a view.
/// </summary>
public enum PhosphorNightVisionPass : byte
{
    None,

    /// <summary>
    ///     The light added to the scene.
    /// </summary>
    Light,

    /// <summary>
    ///     The phosphor image, with the wipe over it while animating.
    /// </summary>
    Image,

    /// <summary>
    ///     The put-on or take-off wipe over the plain scene, while the image isn't shown.
    /// </summary>
    Wipe,
}

/// <summary>
///     Raised on the client, broadcast, when <see cref="PhosphorNightVisionSystem.EffectActive"/> changes.
/// </summary>
[ByRefEvent]
public readonly record struct PhosphorNightVisionEffectChangedEvent(bool Active);

/// <summary>
///     The settings of the night vision source the local viewer sees through, copied from its
///         <see cref="PhosphorNightVisionComponent"/> so that the take-off animation can still play once it is gone.
/// </summary>
public readonly record struct PhosphorNightVisionSettings(
    Color LightingColor,
    Color PhosphorColor,
    float Amplification,
    bool IsCone,
    float ConeAngle,
    float ConeFeather,
    float ConeDistance,
    float ConeDistanceFeather,
    PhosphorNightVisionAnimation Animation,
    TimeSpan AnimationDuration)
{
    public static PhosphorNightVisionSettings From(PhosphorNightVisionComponent component)
    {
        return new PhosphorNightVisionSettings(
            component.LightingColor,
            component.PhosphorColor,
            component.Amplification,
            component.IsCone,
            component.ConeAngle,
            component.ConeFeather,
            component.ConeDistance,
            component.ConeDistanceFeather,
            component.Animation,
            component.WearAnimationDuration);
    }
}

/// <summary>
///     Keeps track of the local viewer's night vision: which source they see through, whether it is switched on, and
///         the put-on and take-off animations. <see cref="PhosphorNightVisionOverlay"/> draws what this says.
/// </summary>
/// <remarks>
///     Ask <see cref="EffectActive"/> whether the effect is working, not whether a source is switched on: switching
///         one on only starts the put-on animation.
/// </remarks>
public sealed partial class PhosphorNightVisionSystem : SharedPhosphorNightVisionSystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private AudioSystem _audioSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;
    [Dependency] private EntityQuery<EyeComponent> _eyeQuery = default!;

    /// <summary>
    ///     What the local viewer's night vision is doing.
    /// </summary>
    public PhosphorNightVisionPhase Phase { get; private set; }

    /// <summary>
    ///     When <see cref="Phase"/> last changed, as of the first frame after it did. Earlier by as much of the
    ///         animation as was skipped, if a fade was turned round partway.
    /// </summary>
    public TimeSpan PhaseStartTime { get; private set; }

    /// <summary>
    ///     The phase changed and its start time is not yet known. A change made while a server state is applied would
    ///         otherwise start at that state's time, which is behind the predicted time frames are drawn at, and the
    ///         animation would be cut short by the difference; so it starts at the next frame.
    /// </summary>
    private bool _phaseStartPending;

    /// <summary>
    ///     How far through its animation the phase started, from 0 to 1.
    /// </summary>
    private float _phaseStartProgress;

    /// <summary>
    ///     The settings of the source the local viewer sees through, or last saw through.
    /// </summary>
    public PhosphorNightVisionSettings Settings { get; private set; }

    /// <summary>
    ///     A source changed and the local viewer's night vision is to be worked out again, at the next frame. Not at
    ///         once: a state reset puts back the server's values, which lag behind the client's prediction, and raises
    ///         the events that ask for this before the client re-predicts; worked out then, a source switched on by
    ///         the client would read as off for a tick, and its night vision would go off and back on.
    /// </summary>
    private bool _refreshPending;

    /// <summary>
    ///     The source the local viewer sees through, or last saw through, whose off sound plays when it goes off.
    /// </summary>
    private EntityUid? _sourceUid;

    /// <summary>
    ///     The off sound of <see cref="_sourceUid"/>, kept for when it is gone.
    /// </summary>
    private SoundSpecifier? _offSound;

    /// <summary>
    ///     Whether the night vision effect is working for the local viewer right now: switched on, and done putting
    ///         on. False from the moment it starts coming off. <see cref="PhosphorNightVisionEffectChangedEvent"/> is
    ///         raised when this changes.
    /// </summary>
    public bool EffectActive => Phase == PhosphorNightVisionPhase.On;

    /// <summary>
    ///     Whether the local viewer's night vision is switched on, whether or not it is still being put on.
    /// </summary>
    public bool SwitchedOn => Phase is PhosphorNightVisionPhase.PuttingOn or PhosphorNightVisionPhase.On;

    public override void Initialize()
    {
        base.Initialize();

        _systemCollectionHookManager.HookAction(OnDependenciesReady);
    }

    private void OnDependenciesReady(IDependencyCollection dependencyCollection)
    {
        var overlay = new PhosphorNightVisionOverlay();
        dependencyCollection.InjectDependencies(overlay, oneOff: true);
        overlay.Initialise();
        _overlayManager.AddOverlay(overlay);
    }

    public override void Shutdown()
    {
        _overlayManager.KsRemoveAndDisposeOverlay<PhosphorNightVisionOverlay>();
        base.Shutdown();
    }

    /// <summary>
    ///     Works out the local viewer's night vision if a source changed, and finishes the put-on and take-off
    ///         animations. Only a timer ends those, so this checks the time while one plays.
    /// </summary>
    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_refreshPending)
        {
            _refreshPending = false;
            ApplyRefresh();
        }

        if (_phaseStartPending)
        {
            PhaseStartTime = _gameTiming.CurTime - Settings.AnimationDuration * _phaseStartProgress;
            _phaseStartPending = false;
        }

        if (Phase is not (PhosphorNightVisionPhase.PuttingOn or PhosphorNightVisionPhase.TakingOff))
            return;

        if (_gameTiming.CurTime < PhaseStartTime + Settings.AnimationDuration)
            return;

        SetPhase(Phase == PhosphorNightVisionPhase.PuttingOn ? PhosphorNightVisionPhase.On : PhosphorNightVisionPhase.Off);
    }

    /// <summary>
    ///     How far through the put-on or take-off animation the night vision is, signed as the shader wants it:
    ///         -1 to 0 while putting on, 0 while on, 0 to 1 while taking off, 1 while off.
    /// </summary>
    public float GetAnimationFraction(TimeSpan curTime)
    {
        var duration = Settings.AnimationDuration;
        var progress = _phaseStartPending
            ? _phaseStartProgress
            : duration <= TimeSpan.Zero
                ? 1f
                : Math.Clamp((float)((curTime - PhaseStartTime) / duration), 0f, 1f);

        return Phase switch
        {
            PhosphorNightVisionPhase.PuttingOn => progress - 1f,
            PhosphorNightVisionPhase.On => 0f,
            PhosphorNightVisionPhase.TakingOff => progress,
            _ => 1f,
        };
    }

    /// <summary>
    ///     How strongly the night vision image shows over the plain scene, from 0 to 1. A wipe swaps it in and out
    ///         whole, halfway through.
    /// </summary>
    public float GetImageStrength(TimeSpan curTime)
    {
        var animationFraction = GetAnimationFraction(curTime);
        return Settings.Animation == PhosphorNightVisionAnimation.Fade
            ? 1f - MathF.Abs(animationFraction)
            : animationFraction is >= -0.5f and < 0.5f ? 1f : 0f;
    }

    /// <summary>
    ///     What to draw into a render pass. Only views through the local viewer's eye get anything. The levels of a
    ///         z-level stack are drawn on top of each other, the viewer's own after those below: that one gets the image, over
    ///         all of them at once, and the others only the added light. A lift overhead comes after even that one, so it
    ///         gets the image too: the floor under it is put through it twice, but else the lift would show in its own
    ///         colours, and outside the view cone.
    /// </summary>
    /// <param name="space">The overlay space being drawn.</param>
    /// <param name="viewEye">The real eye the view is through, not a stand-in for it.</param>
    /// <param name="mapId">The map the pass draws.</param>
    /// <param name="overheadGap">Whether that map is a lift's, above the viewer.</param>
    public PhosphorNightVisionPass GetPass(OverlaySpace space, IEye? viewEye, MapId mapId, TimeSpan curTime, bool overheadGap = false)
    {
        if (Phase == PhosphorNightVisionPhase.Off
            || viewEye == null
            || !_eyeQuery.TryComp(_playerManager.LocalEntity, out var eyeComponent)
            || eyeComponent.Eye != viewEye)
            return PhosphorNightVisionPass.None;

        var showsImage = GetImageStrength(curTime) > 0f;

        if (space == PhosphorNightVisionOverlay.LightSpace)
            return showsImage ? PhosphorNightVisionPass.Light : PhosphorNightVisionPass.None;

        if (mapId != viewEye.Position.MapId && !overheadGap)
            return PhosphorNightVisionPass.None;

        if (showsImage)
            return PhosphorNightVisionPass.Image;

        if (Settings.Animation != PhosphorNightVisionAnimation.Wipe)
            return PhosphorNightVisionPass.None;

        return GetAnimationFraction(curTime) is 1f or -1f ? PhosphorNightVisionPass.None : PhosphorNightVisionPass.Wipe;
    }

    private void SetPhase(PhosphorNightVisionPhase phase, float startProgress = 0f)
    {
        var wasActive = EffectActive;
        Phase = phase;
        _phaseStartProgress = startProgress;
        _phaseStartPending = true;

        if (wasActive == EffectActive)
            return;

        var ev = new PhosphorNightVisionEffectChangedEvent(EffectActive);
        RaiseLocalEvent(ref ev);
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(LocalPlayerAttachedEvent args)
    {
        RefreshOverlay(args.Entity);
    }

    [SubscribeLocalEvent]
    private void OnPlayerDetached(LocalPlayerDetachedEvent args)
    {
        _refreshPending = false;
        SwitchOff(playSound: false);
    }

    [SubscribeNetworkEvent]
    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _refreshPending = false;
        SwitchOff(playSound: false);
    }

    [SubscribeLocalEvent]
    private void OnHandleState(Entity<PhosphorNightVisionComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        // Worn goggles switched by the server refresh their wearer, who is the viewer.
        if (entity.Comp.RelayOverlay && _containerSystem.TryGetContainingContainer(entity.Owner, out var container))
        {
            RefreshOverlay(container.Owner);
            return;
        }

        RefreshOverlay(entity);
    }

    public override void RefreshOverlay(EntityUid viewerUid, Entity<PhosphorNightVisionComponent>? activeNightVision = null)
    {
        if (viewerUid != _playerManager.LocalEntity)
            return;

        _refreshPending = true;
    }

    /// <summary>
    ///     Works the local viewer's night vision out from their sources as they are now, after the frame's prediction.
    /// </summary>
    private void ApplyRefresh()
    {
        if (_playerManager.LocalEntity is not { } viewerUid)
        {
            SwitchOff(playSound: false);
            return;
        }

        var ev = new RefreshPhosphorNightVisionEvent();
        RaiseLocalEvent(viewerUid, ref ev);

        if (TryPickSource(viewerUid, ev.Entities, out var source))
            SwitchOn(source, viewerUid);
        else
            SwitchOff(playSound: true);
    }

    /// <summary>
    ///     The source the viewer sees through: the first prioritised one that is switched on, or else the last one.
    ///         One on the viewer itself counts only if it doesn't relay to a wearer, and a worn one only if it does.
    /// </summary>
    private static bool TryPickSource(
        EntityUid viewerUid,
        HashSet<Entity<PhosphorNightVisionComponent>> candidates,
        out Entity<PhosphorNightVisionComponent> source)
    {
        source = default;
        var found = false;
        foreach (var candidate in candidates)
        {
            if (!candidate.Comp.Enabled)
                continue;

            if (candidate.Comp.RelayOverlay == (candidate.Owner == viewerUid))
                continue;

            source = candidate;
            found = true;

            if (candidate.Comp.Prioritized)
                break;
        }

        return found;
    }

    /// <summary>
    ///     How far in the last source's image is, if that one fades; else 0.
    /// </summary>
    private float GetFadeStrength()
        => Settings.Animation == PhosphorNightVisionAnimation.Fade ? GetImageStrength(_gameTiming.CurTime) : 0f;

    private void SwitchOn(Entity<PhosphorNightVisionComponent> source, EntityUid viewerUid)
    {
        var fadeStrength = GetFadeStrength();
        Settings = PhosphorNightVisionSettings.From(source.Comp);
        _sourceUid = source;
        _offSound = source.Comp.OffSound;

        if (SwitchedOn)
            return;

        // From one body that sees in the dark into another, the image stays up rather than fading in again.
        SetPhase(PhosphorNightVisionPhase.PuttingOn, startProgress: Settings.Animation == PhosphorNightVisionAnimation.Fade ? fadeStrength : 0f);
        _audioSystem.PlayLocal(source.Comp.OnSound, source, viewerUid);
    }

    private void SwitchOff(bool playSound)
    {
        if (!SwitchedOn)
            return;

        SetPhase(PhosphorNightVisionPhase.TakingOff, startProgress: Settings.Animation == PhosphorNightVisionAnimation.Fade ? 1f - GetFadeStrength() : 0f);

        // From the source if it is still about, as the on sound was; else from the viewer.
        if (playSound && _playerManager.LocalEntity is { } viewerUid)
        {
            var soundSource = _sourceUid is { } sourceUid && !TerminatingOrDeleted(sourceUid) ? sourceUid : viewerUid;
            _audioSystem.PlayLocal(_offSound, soundSource, viewerUid);
        }
    }
}
