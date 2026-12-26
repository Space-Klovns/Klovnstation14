using System.Numerics;
using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Audio;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.EmoteAudioEffect;
using Content.Shared._KS14.Voice;
using Content.Shared.Verbs;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Client.Replays.Playback;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Replays;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Voice;

/// <summary>
///     Plays relayed voice positionally.
///
///     The engine gives content no streaming audio source, only whole-buffer sources (<see cref="IAudioManager.LoadAudioRaw"/>
///         plus <see cref="IAudioManager.CreateAudioSource"/>). So each talker's audio is reassembled into a jitter buffer
///         and played as a chain of short chunks. To hide the seams, every chunk also carries the first
///         <see cref="OverlapSamples"/> of the following audio, faded out, and the next chunk starts with those same samples
///         faded in, timed by <see cref="KsVoiceChunkTiming"/> so the two line up to the sample whatever the frame rate.
///
///     Sources are positioned by hand every frame, as the engine's MIDI renderer does for its own streaming sources.
///         The sources are plain OpenAL sources that are never networked, so the only networked things playback depends
///         on are the voice packets themselves and the speaker's entity, for its position.
///
///     A talker's playback state lives on their entity, in <see cref="KsVoicePlaybackComponent"/>, along with whether
///         the local player muted them. The one exception is a talker whose entity this client doesn't know yet (voice
///         packets and entity state travel separately): their audio waits in <see cref="_pendingSpeakers"/>, since
///         there is no entity to hold it, and moves onto the entity as soon as it arrives.
/// </summary>
public sealed partial class KsVoicePlaybackSystem : EntitySystem
{
    [Dependency] private KsVoiceNetManager _voiceNetManager = default!;
    [Dependency] private IAudioManager _audioManager = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IReplayRecordingManager _replayRecordingManager = default!;
    [Dependency] private IReplayPlaybackManager _replayPlaybackManager = default!;
    [Dependency] private AudioSystem _audioSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private AudioEffectSystem _audioEffectSystem = default!;
    [Dependency] private EmoteAudioEffectSystem _emoteAudioEffectSystem = default!;

    [Dependency] private EntityQuery<KsVoicePlaybackComponent> _playbackQuery = default!;

    /// <summary>
    ///     Decoding space shared by every talker (all decoding happens on the main thread): the longest packet or
    ///         concealed gap, whichever is larger.
    /// </summary>
    private readonly short[] _decodeScratch = new short[Math.Max(KsVoiceConstants.MaxChunkSamples, KsVoiceOpus.MaxConcealSamples)];

    /// <summary>
    ///     The replay tick before the current jump, to tell a rewind from a step forward.
    /// </summary>
    private GameTick _replayTickBeforeJump;

    private bool _enabled;
    private bool _hearEnabled;
    private float _volume;
    private float _range;
    private int _jitterSamples;
    private float _frameEstimate = 1f / 60f;

    /// <summary>
    ///     Voice frames received since startup, for tests and diagnostics.
    /// </summary>
    public int ReceivedFrameCount { get; private set; }

    /// <summary>
    ///     Chunks started with an effect from the talker's gear (a mask's muffling), for tests and diagnostics. Counted
    ///         when the effect is asked for, since headless clients can't create the effect itself.
    /// </summary>
    public int EffectedChunkCount { get; private set; }

    /// <summary>
    ///     Chunks started, effect or not, for tests and diagnostics: the count <see cref="EffectedChunkCount"/> is out of.
    /// </summary>
    public int StartedChunkCount { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.VoiceEnabled, value =>
        {
            _enabled = value;
            if (!value)
                StopAll();
        }, invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.VoiceHearEnabled, value =>
        {
            _hearEnabled = value;
            if (!value)
                StopAll();
        }, invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.VoiceVolume, value => _volume = Math.Max(0f, value), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.VoiceRange, value => _range = value, invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.VoiceJitterBufferMs, value =>
            _jitterSamples = Math.Clamp(value, 20, 1000) * KsVoiceConstants.SampleRate / 1000, invokeImmediately: true);

        _voiceNetManager.FrameReceived += OnFrameReceived;
        _replayPlaybackManager.BeforeSetTick += OnBeforeReplayJump;
        _replayPlaybackManager.AfterSetTick += OnAfterReplayJump;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _voiceNetManager.FrameReceived -= OnFrameReceived;
        _replayPlaybackManager.BeforeSetTick -= OnBeforeReplayJump;
        _replayPlaybackManager.AfterSetTick -= OnAfterReplayJump;
        StopAll();
    }

    public bool IsLocallyMuted(EntityUid speakerUid)
        => TryGetPlayback(speakerUid, out var playbackComponent) && playbackComponent.LocallyMuted;

    public void SetLocallyMuted(EntityUid speakerUid, bool muted)
    {
        if (muted)
        {
            EnsureComp<KsVoicePlaybackComponent>(speakerUid).LocallyMuted = true;
            return;
        }

        if (!TryGetPlayback(speakerUid, out var playbackComponent))
            return;

        playbackComponent.LocallyMuted = false;
        if (playbackComponent.Speaker == null)
            RemComp(speakerUid, playbackComponent);
    }

    /// <summary>
    ///     A talker's playback component, if it's live. One removed with <see cref="EntitySystem.RemCompDeferred"/> (as a
    ///         finished utterance's is, from inside the enumeration in <see cref="FrameUpdate"/>) is shut down but stays
    ///         stored until the end of the tick, and must not count.
    /// </summary>
    private bool TryGetPlayback(EntityUid speakerUid, [NotNullWhen(true)] out KsVoicePlaybackComponent? playbackComponent)
    {
        return _playbackQuery.TryComp(speakerUid, out playbackComponent) &&
               playbackComponent.LifeStage <= ComponentLifeStage.Running;
    }

    private void OnFrameReceived(KsVoiceFrameMessage message)
    {
        // A client-side recording keeps what this player heard, like it keeps their popups.
        if (_replayRecordingManager.IsRecording)
            _replayRecordingManager.RecordClientMessage(ToReplayEvent(message));

        HandleFrame(message);
    }

    /// <summary>
    ///     What a client-side recording keeps of a frame: everything, and, for one heard through a crew vehicle's hull,
    ///         the map its position is on, which is the one this player's eye is on. Public so tests can check it without
    ///         recording a replay.
    /// </summary>
    public KsVoiceReplayFrameEvent ToReplayEvent(KsVoiceFrameMessage message)
    {
        MapCoordinates? hullCoordinates = message.HasPosition
            ? new MapCoordinates(message.Position, _audioSystem.GetListenerCoordinates().MapId)
            : null;

        return new KsVoiceReplayFrameEvent(message.Source,
            message.Sequence,
            message.Codec,
            message.StreamStart,
            message.Payload,
            hullCoordinates: hullCoordinates,
            hullRange: message.HullRange);
    }

    /// <summary>
    ///     Voice in a replay being watched. Only replays raise this: the server records it and never sends it. Rewinding
    ///         stops what's playing (<see cref="OnAfterReplayJump"/>), and <c>ContentReplayPlaybackManager</c> drops what
    ///         a skip passes over.
    /// </summary>
    [SubscribeNetworkEvent]
    private void OnReplayFrame(KsVoiceReplayFrameEvent args)
        => HandleFrame(args.Source,
            args.Sequence,
            new KsVoicePacket(args.Codec, args.Payload, args.StreamStart),
            args.HullCoordinates?.Position,
            hullRange: KsVoiceFrameMessage.SanitizeHullRange(args.HullRange),
            hullMapId: args.HullCoordinates?.MapId);

    /// <summary>
    ///     Accepts one relayed voice frame, as if it had just arrived from the server. Public so tests can drive playback
    ///         without a network.
    /// </summary>
    public void HandleFrame(KsVoiceFrameMessage message)
        => HandleFrame(message.Source,
            message.Sequence,
            new KsVoicePacket(message.Codec, message.Payload, message.StreamStart),
            message.HasPosition ? message.Position : null,
            hullRange: message.HasPosition ? KsVoiceFrameMessage.SanitizeHullRange(message.HullRange) : 0f);

    /// <param name="hullPosition">
    ///     Where the talker is heard from when it is through a crew vehicle's hull, otherwise null: they are heard from
    ///         wherever their entity is.
    /// </param>
    /// <param name="hullRange">
    ///     How far they are heard from there when that is not the voice range setting's, otherwise zero.
    /// </param>
    /// <param name="hullMapId">
    ///     The map <paramref name="hullPosition"/> is on, when it is not whichever the listener is on: in a replay, the
    ///         camera can be anywhere.
    /// </param>
    private void HandleFrame(
        NetEntity speakerNetEntity,
        ushort sequence,
        KsVoicePacket packet,
        Vector2? hullPosition,
        float hullRange = 0f,
        MapId? hullMapId = null)
    {
        ReceivedFrameCount++;

        if (!_enabled || !_hearEnabled || packet.Payload.Length == 0)
            return;

        // Kept encoded until its turn: Opus is stateful, so packets have to be decoded in sequence order, which is
        //      only known once the jitter buffer has put them in it.
        var speaker = hullPosition is { } heardPosition
            ? ResolveHullSpeaker(speakerNetEntity, heardPosition, hullRange, hullMapId)
            : ResolveSpeaker(speakerNetEntity);
        speaker.LastReceived = _gameTiming.RealTime;
        speaker.Receive(sequence, packet, _jitterSamples, _decodeScratch);
    }

    private void OnBeforeReplayJump()
    {
        _replayTickBeforeJump = _gameTiming.CurTick;
    }

    /// <summary>
    ///     After a rewind, stops every talker: their sequence numbers go backwards, which the jitter buffer would take as
    ///         stale audio and drop. Stepping forward, which scrubbing does every tick, leaves playback alone.
    /// </summary>
    private void OnAfterReplayJump()
    {
        if (_gameTiming.CurTick < _replayTickBeforeJump)
            StopAll();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _gameTiming.RealTime;
        _frameEstimate = MathF.Max(frameTime, _frameEstimate * FrameEstimateDecay);

        // Before the enumeration below, since a talker whose entity has arrived gains a component here.
        if (_pendingSpeakers.Count > 0)
            UpdatePendingSpeakers(now);

        var listenerCoordinates = _audioSystem.GetListenerCoordinates();
        var playbackEnumerator = EntityQueryEnumerator<KsVoicePlaybackComponent>();
        while (playbackEnumerator.MoveNext(out var speakerUid, out var playbackComponent))
        {
            if (playbackComponent.LifeStage > ComponentLifeStage.Running || playbackComponent.Speaker is not { } speaker)
                continue;

            speaker.DisposeFinished();
            Schedule(speakerUid, speaker, now);
            UpdateSources(speaker, speakerUid, playbackComponent.LocallyMuted, listenerCoordinates, now);

            if (now - speaker.LastReceived <= SpeakerTimeout || speaker.HasSources)
                continue;

            // Finished talking. A local mute outlives the utterance; nothing else here does.
            speaker.Dispose();
            playbackComponent.Speaker = null;
            if (!playbackComponent.LocallyMuted)
                RemCompDeferred(speakerUid, playbackComponent);
        }

        if (_hullSpeakers.Count > 0)
            UpdateHullSpeakers(now, listenerCoordinates);
    }

    [SubscribeLocalEvent]
    private void OnGetVerbs(GetVerbsEvent<Verb> args)
    {
        if (!_enabled ||
            args.Target == _playerManager.LocalEntity ||
            !HasComp<KsVoiceIndicatorComponent>(args.Target))
        {
            return;
        }

        var targetUid = args.Target;
        var muted = IsLocallyMuted(targetUid);

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(muted ? "ks-voice-verb-unmute-local" : "ks-voice-verb-mute-local"),
            ClientExclusive = true,
            Act = () => SetLocallyMuted(targetUid, !muted),
        });
    }
}
