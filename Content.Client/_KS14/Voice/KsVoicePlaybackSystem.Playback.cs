using System.Numerics;
using Content.Shared._KS14.Voice;
using Content.Shared.Chat.Prototypes;
using Robust.Shared.Map;

namespace Content.Client._KS14.Voice;

/// <summary>
///     Turns each talker's buffered audio into a chain of crossfaded chunks, and places their sources every frame.
/// </summary>
public sealed partial class KsVoicePlaybackSystem
{
    private const int ChunkSamples = KsVoiceConstants.SampleRate * 120 / 1000;
    private const int OverlapSamples = KsVoiceConstants.SampleRate * 20 / 1000;
    private const float OverlapSeconds = (float)OverlapSamples / (float)KsVoiceConstants.SampleRate;

    /// <summary>
    ///     Fade applied at a chunk edge that isn't crossfaded (the start or end of an utterance), just long enough to
    ///         avoid a click without eating into the speech.
    /// </summary>
    private const int DeclickSamples = KsVoiceConstants.SampleRate * 2 / 1000;

    /// <summary>
    ///     A talker silent for this long has finished their utterance, so whatever is still buffered is played out
    ///         rather than held back waiting for more.
    /// </summary>
    private static readonly TimeSpan FlushAfter = TimeSpan.FromMilliseconds(100);

    /// <summary>
    ///     Per-frame decay of the peak-held frame-time estimate: it jumps up on a slow frame and relaxes over a few dozen
    ///         frames, so a single hitch makes scheduling more careful for a moment rather than causing a dropout.
    /// </summary>
    private const float FrameEstimateDecay = 0.95f;

    /// <summary>
    ///     Occlusion is a physics raycast; per talker, refresh it at this interval rather than every frame.
    /// </summary>
    private static readonly TimeSpan OcclusionInterval = TimeSpan.FromMilliseconds(100);

    private void Schedule(EntityUid speakerUid, KsVoiceSpeaker speaker, TimeSpan now)
    {
        if (!speaker.Started)
        {
            // Wait for a full jitter buffer, unless the talker has already stopped: an utterance shorter than
            //      the buffer would otherwise never play.
            if (speaker.BufferedSamples < _jitterSamples &&
                !(speaker.BufferedSamples > 0 && now - speaker.LastReceived > FlushAfter))
            {
                return;
            }

            speaker.Started = true;
            StartChunk(speakerUid, speaker, padSamples: 0, seekSeconds: 0f);
            return;
        }

        var remaining = speaker.RemainingSeconds(now);
        var startAt = speaker.PreviousHadLookahead ? OverlapSeconds : 0f;
        if (!KsVoiceChunkTiming.ShouldStartNext(remaining, startAt, _frameEstimate))
            return;

        // Enough for a chunk that can carry its own lookahead, or the talker has stopped and this is the tail.
        if (speaker.BufferedSamples >= OverlapSamples * 2 ||
            speaker.BufferedSamples > 0 && now - speaker.LastReceived > FlushAfter)
        {
            var (padSamples, seekSeconds) = KsVoiceChunkTiming.Align(remaining, startAt);
            StartChunk(speakerUid, speaker, padSamples, seekSeconds);
            return;
        }

        if (remaining > 0f)
            return;

        // Starved mid-utterance: the current chunk has faded itself out, so wait to rebuffer. Its lookahead was
        //      played (faded out) but never crossfaded into anything; drop it rather than play it twice.
        speaker.Started = false;
        speaker.DropPlayedLookahead(OverlapSamples);
    }

    /// <param name="speakerUid">The talker's entity.</param>
    /// <param name="speaker">The talker's playback state.</param>
    /// <param name="padSamples">Leading silence, so a chunk started early still begins on time.</param>
    /// <param name="seekSeconds">How far to skip in, so a chunk started late still lines up.</param>
    private void StartChunk(EntityUid speakerUid, KsVoiceSpeaker speaker, int padSamples, float seekSeconds)
    {
        var audio = speaker.TakeChunk(ChunkSamples, OverlapSamples, out var hasLookahead);
        if (audio.Length == 0)
            return;

        // Crossfade only across edges that actually overlap another chunk; anything else just gets de-clicked.
        ApplyFades(audio,
            fadeInSamples: speaker.PreviousHadLookahead ? OverlapSamples : DeclickSamples,
            fadeOutSamples: hasLookahead ? OverlapSamples : DeclickSamples);
        speaker.PreviousHadLookahead = hasLookahead;

        var samples = audio;
        if (padSamples > 0)
        {
            samples = new short[padSamples + audio.Length];
            audio.CopyTo(samples, padSamples);
        }

        var stream = _audioManager.LoadAudioRaw(samples, 1, KsVoiceConstants.SampleRate);
        var source = _audioManager.CreateAudioSource(stream);
        if (source == null)
        {
            stream.Dispose();
            return;
        }

        source.Global = false;
        source.MaxDistance = MaxDistanceOf(speaker);
        source.ReferenceDistance = 1f;
        source.RolloffFactor = 1f;
        source.Gain = 0f;
        StartedChunkCount++;

        // What the talker wears does to their voice what it does to their emotes (a mask muffles both). Asked every
        //      chunk, so putting a mask on or off mid-sentence takes effect within 120 ms.
        if (speakerUid.IsValid() && _emoteAudioEffectSystem.GetEffect(speakerUid, EmoteCategory.Vocal) is { } preset)
        {
            EffectedChunkCount++;
            _audioEffectSystem.TryAddEffect(source, preset);
        }

        var chunk = new KsVoiceChunk(source, stream, (float)samples.Length / (float)KsVoiceConstants.SampleRate, seekSeconds);
        speaker.AddChunk(chunk);

        // Position it before it makes any sound.
        speaker.PendingStart = chunk;
    }

    /// <summary>
    ///     How far a talker is heard, which their sources are capped at: the voice range setting, unless the server said
    ///         otherwise (a crew vehicle's intercom).
    /// </summary>
    private float MaxDistanceOf(KsVoiceSpeaker speaker)
        => speaker.HullRange > 0f ? speaker.HullRange : _range;

    /// <param name="hullPosition">
    ///     Where the talker is heard from when it is through a crew vehicle's hull, on the listener's map unless
    ///         <see cref="KsVoiceSpeaker.HullMapId"/> says otherwise, with no
    ///         occlusion: the hull is what separates them, and speech is meant to carry through it.
    /// </param>
    private void UpdateSources(KsVoiceSpeaker speaker, EntityUid speakerUid, bool locallyMuted, MapCoordinates listenerCoordinates, TimeSpan now, Vector2? hullPosition = null)
    {
        var maxDistance = MaxDistanceOf(speaker);
        var gain = locallyMuted ? 0f : _volume;
        var speakerCoordinates = hullPosition is { } heardPosition
            ? new MapCoordinates(heardPosition, speaker.HullMapId ?? listenerCoordinates.MapId)
            : _transformSystem.GetMapCoordinates(speakerUid);
        var delta = speakerCoordinates.Position - listenerCoordinates.Position;
        var distance = delta.Length();

        var audible = speakerCoordinates.MapId != MapId.Nullspace &&
                      speakerCoordinates.MapId == listenerCoordinates.MapId &&
                      distance <= maxDistance;
        speaker.Audible = audible;

        if (!audible || hullPosition != null)
        {
            speaker.Occlusion = 0f;
        }
        else if (now >= speaker.OcclusionRefreshAt || speaker.PendingStart != null)
        {
            speaker.Occlusion = _audioSystem.GetOcclusion(listenerCoordinates, delta, distance, ignoredEnt: speakerUid);
            speaker.OcclusionRefreshAt = now + OcclusionInterval;
        }

        var occlusion = speaker.Occlusion;

        foreach (var chunk in speaker.Chunks)
        {
            chunk.Source.Gain = audible ? gain : 0f;
            chunk.Source.MaxDistance = maxDistance;
            chunk.Source.Position = distance < 0.01f ? listenerCoordinates.Position : speakerCoordinates.Position;
            chunk.Source.Occlusion = occlusion;
        }

        if (speaker.PendingStart is { } pendingChunk)
        {
            speaker.PendingStart = null;
            if (pendingChunk.SeekSeconds > 0f)
                pendingChunk.Source.PlaybackPosition = pendingChunk.SeekSeconds;

            pendingChunk.Source.StartPlaying();
            pendingChunk.Started = true;
            speaker.LastChunkEndsAt = now + TimeSpan.FromSeconds((double)(pendingChunk.LengthSeconds - pendingChunk.SeekSeconds));
        }
    }

    /// <summary>
    ///     Linear fades over the first <paramref name="fadeInSamples"/> and the last <paramref name="fadeOutSamples"/>.
    ///         Equal-length linear fades sum to unity across two overlapping chunks.
    /// </summary>
    private static void ApplyFades(Span<short> samples, int fadeInSamples, int fadeOutSamples)
    {
        var fadeIn = Math.Min(fadeInSamples, samples.Length / 2);
        for (var i = 0; i < fadeIn; i++)
            samples[i] = (short)((float)samples[i] * ((float)i / (float)fadeIn));

        var fadeOut = Math.Min(fadeOutSamples, samples.Length / 2);
        for (var i = 0; i < fadeOut; i++)
        {
            var index = samples.Length - 1 - i;
            samples[index] = (short)((float)samples[index] * ((float)i / (float)fadeOut));
        }
    }
}
