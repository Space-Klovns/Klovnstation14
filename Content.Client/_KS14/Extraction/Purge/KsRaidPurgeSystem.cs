using System.Numerics;
using Content.Client.Camera;
using Content.Shared._KS14.Extraction.Purge;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Extraction.Purge;

/// <summary>
///     The purge as the local player sees it, worked out every frame from the clock of the map they are on
///         (<see cref="KsRaidPurgeClockComponent"/>): the stage's klaxon, static, red edges and jolts through the lead-up,
///         then the front spreading from the origin, and the flash as it passes the player. Nothing is kept from one
///         frame to the next that a later end time would not undo: a moved end changes everything at once. Off the
///         map, or on one with no clock, there is nothing.
/// </summary>
public sealed partial class KsRaidPurgeSystem : KsSharedRaidPurgeSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private CameraRecoilSystem _cameraRecoilSystem = default!;
    [Dependency] private EntityQuery<KsRaidPurgeClockComponent> _clockQuery = default!;

    /// <summary>
    ///     The front bends the world first and the screen static covers it, never a tie.
    /// </summary>
    private const int WaveOverlayZIndex = 0;
    private const int ScreenOverlayZIndex = 1;

    private static readonly ProtoId<ShaderPrototype> StaticShader = "KsColorStatic";
    private static readonly ProtoId<ShaderPrototype> BorderShader = "KsRaidPurgeBorder";
    private static readonly ProtoId<ShaderPrototype> WaveShader = "KsRaidPurgeWave";

    /// <summary>
    ///     The raid map whose purge is shown, null if none.
    /// </summary>
    private EntityUid? _mapUid;

    private EntityUid? _klaxonStream;
    private TimeSpan _nextShake;
    private TimeSpan _passTime;
    private KsRaidPurgeScreenOverlay? _screenOverlay;
    private KsRaidPurgeWaveOverlay? _waveOverlay;

    /// <summary>
    ///     The index of the lead-up stage shown, -1 if none (before the first, and from the pulse on).
    /// </summary>
    public int CurrentStage { get; private set; } = -1;

    /// <summary>
    ///     The klaxon looping now, if any.
    /// </summary>
    public SoundSpecifier? Klaxon { get; private set; }

    /// <summary>
    ///     The front has passed the local player. Set once per raid map.
    /// </summary>
    public bool PulsePassed { get; private set; }

    public override void Shutdown()
    {
        base.Shutdown();
        Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_playerManager.LocalEntity is not { } localUid
            || Transform(localUid).MapUid is not { } mapUid
            || !_clockQuery.TryComp(mapUid, out var clockComponent))
        {
            Clear();
            return;
        }

        if (mapUid != _mapUid)
        {
            Clear();
            _mapUid = mapUid;
        }

        var now = _gameTiming.CurTime + _gameTiming.TickRemainder;
        var sequence = ProtoMan.Index(clockComponent.Sequence);
        var remaining = clockComponent.EndTime - now;
        var stageIndex = remaining > TimeSpan.Zero ? sequence.GetStage(remaining) : -1;
        var stage = stageIndex >= 0 ? sequence.Stages[stageIndex] : null;

        if (stageIndex != CurrentStage)
        {
            CurrentStage = stageIndex;
            _nextShake = now + (stage?.ShakeInterval ?? TimeSpan.Zero);
        }

        SetKlaxon(stage?.Klaxon);
        if (stage?.ShakeInterval is { } shakeInterval && now >= _nextShake)
        {
            Kick(localUid, stage.ShakeStrength);
            _nextShake = now + shakeInterval;
        }

        var (passStatic, flash) = UpdatePulse((mapUid, clockComponent), sequence, localUid, now);
        var staticStrength = MathF.Max(KsRaidPurgeStaticMath.StageStrength(sequence.Stages, sequence.StaticFadeTime, remaining), passStatic);
        SetScreen(
            staticStrength * KsRaidPurgeStaticMath.JitterFactor(now, sequence.StaticJitter),
            stage?.BorderIntensity ?? 0f,
            flash);
    }

    /// <summary>
    ///     The front, and its passing the local player.
    /// </summary>
    /// <returns>The static and the flash it leaves on the player's screen.</returns>
    private (float Static, Color Flash) UpdatePulse(
        Entity<KsRaidPurgeClockComponent> map,
        KsRaidPurgeSequencePrototype sequence,
        EntityUid localUid,
        TimeSpan now)
    {
        var pulse = sequence.Pulse;
        var radius = map.Comp.Purging ? GetFrontRadius(map.Comp, now) : null;
        if (radius is not { } frontRadius)
        {
            SetWave(null, default, 0f);
            return (0f, Color.Transparent);
        }

        var origin = GetOrigin(map.Comp);
        SetWave(float.IsPositiveInfinity(frontRadius) ? null : pulse, origin, frontRadius);

        if (!PulsePassed
            && (_transformSystem.GetWorldPosition(localUid) - origin.Position).Length() <= frontRadius)
        {
            PulsePassed = true;
            _passTime = now;
            Kick(localUid, pulse.PassKick);
            if (pulse.PassSound != null)
                _audioSystem.PlayGlobal(pulse.PassSound, Filter.Local(), recordReplay: false);
        }

        if (!PulsePassed)
            return (0f, Color.Transparent);

        var flashLeft = pulse.FlashTime > TimeSpan.Zero
            ? 1f - (float) ((now - _passTime) / pulse.FlashTime)
            : 0f;
        var passStatic = KsRaidPurgeStaticMath.Fade(0f, pulse.PassStaticIntensity, now - _passTime, sequence.StaticFadeTime);
        return (passStatic, pulse.FlashColor.WithAlpha(pulse.FlashColor.A * Math.Clamp(flashLeft, 0f, 1f)));
    }

    private void Kick(EntityUid localUid, float strength)
    {
        // Only the look of it, on this client: a roll nobody else needs to agree with.
        var random = new System.Random((int) _gameTiming.CurTick.Value);
        var direction = new Angle(random.NextDouble() * Math.Tau).ToVec();
        _cameraRecoilSystem.KickCamera(localUid, direction * strength);
    }

    private void SetKlaxon(SoundSpecifier? klaxon)
    {
        if (ReferenceEquals(klaxon, Klaxon))
            return;

        _klaxonStream = _audioSystem.Stop(_klaxonStream);
        Klaxon = klaxon;
        if (klaxon != null)
            _klaxonStream = _audioSystem.PlayGlobal(klaxon, Filter.Local(), recordReplay: false, klaxon.Params.WithLoop(true))?.Entity;
    }

    /// <summary>
    ///     The screen overlay is there exactly while it has something to draw.
    /// </summary>
    private void SetScreen(float staticIntensity, float borderIntensity, Color flash)
    {
        if (staticIntensity <= 0f && borderIntensity <= 0f && flash.A <= 0f)
        {
            RemoveOverlay(ref _screenOverlay);
            return;
        }

        if (_screenOverlay == null)
        {
            _screenOverlay = new KsRaidPurgeScreenOverlay(
                _eyeManager,
                ProtoMan.Index(StaticShader).InstanceUnique(),
                ProtoMan.Index(BorderShader).InstanceUnique())
            {
                ZIndex = ScreenOverlayZIndex,
            };
            _overlayManager.AddOverlay(_screenOverlay);
        }

        _screenOverlay.StaticIntensity = staticIntensity;
        _screenOverlay.BorderIntensity = borderIntensity;
        _screenOverlay.Flash = flash;
    }

    /// <summary>
    ///     The wave overlay is there exactly while the front spreads over the facility (<paramref name="pulse"/> not null).
    /// </summary>
    private void SetWave(KsRaidPurgePulse? pulse, Robust.Shared.Map.MapCoordinates origin, float radius)
    {
        if (pulse == null)
        {
            RemoveOverlay(ref _waveOverlay);
            return;
        }

        if (_waveOverlay == null)
        {
            _waveOverlay = new KsRaidPurgeWaveOverlay(ProtoMan.Index(WaveShader).InstanceUnique())
            {
                ZIndex = WaveOverlayZIndex,
            };
            _overlayManager.AddOverlay(_waveOverlay);
        }

        _waveOverlay.Pulse = pulse;
        _waveOverlay.Origin = origin;
        _waveOverlay.Radius = radius;
    }

    private void RemoveOverlay<T>(ref T? overlay) where T : Overlay
    {
        if (overlay == null)
            return;

        _overlayManager.RemoveOverlay(overlay);
        overlay.Dispose();
        overlay = null;
    }

    /// <summary>
    ///     Everything off: the player left the map, or it has no clock.
    /// </summary>
    private void Clear()
    {
        SetKlaxon(null);
        RemoveOverlay(ref _screenOverlay);
        RemoveOverlay(ref _waveOverlay);
        CurrentStage = -1;
        PulsePassed = false;
        _mapUid = null;
    }
}
