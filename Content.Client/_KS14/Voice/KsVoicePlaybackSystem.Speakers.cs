using System.Numerics;
using Content.Shared._KS14.Voice;
using Robust.Shared.Map;

namespace Content.Client._KS14.Voice;

/// <summary>
///     Where each talker's playback state is held: on their entity, waiting for it, or, for those heard through a crew
///         vehicle's hull, apart from it.
/// </summary>
public sealed partial class KsVoicePlaybackSystem
{
    private static readonly TimeSpan SpeakerTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     Audio from talkers whose entity this client doesn't know yet, keyed by the entity it's for. Only a holding
    ///         area: each entry moves onto its entity's <see cref="KsVoicePlaybackComponent"/> when the entity arrives,
    ///         or is dropped after <see cref="SpeakerTimeout"/>.
    /// </summary>
    private readonly Dictionary<NetEntity, KsVoiceSpeaker> _pendingSpeakers = [];
    private readonly List<NetEntity> _scratchPendingDone = [];

    /// <summary>
    ///     Talkers heard through a crew vehicle's hull, keyed by their entity, which this client may not know at all:
    ///         whoever is inside is not sent to those outside. They are not played from their entity but from the place the
    ///         server says (<see cref="KsVoiceFrameMessage.Position"/>), which it keeps up to date with every packet.
    /// </summary>
    private readonly Dictionary<NetEntity, KsVoiceSpeaker> _hullSpeakers = [];
    private readonly List<NetEntity> _scratchHullDone = [];

    /// <summary>
    ///     Buffered samples waiting to play for a talker, or -1 if we aren't tracking them. For tests and diagnostics.
    /// </summary>
    public int GetBufferedSamples(NetEntity speakerNetEntity)
    {
        if (_hullSpeakers.TryGetValue(speakerNetEntity, out var hullSpeaker))
            return hullSpeaker.BufferedSamples;

        if (_pendingSpeakers.TryGetValue(speakerNetEntity, out var pendingSpeaker))
            return pendingSpeaker.BufferedSamples;

        return TryGetEntity(speakerNetEntity, out var speakerUid) &&
               TryGetPlayback(speakerUid.Value, out var playbackComponent) &&
               playbackComponent.Speaker is { } speaker
            ? speaker.BufferedSamples
            : -1;
    }

    /// <summary>
    ///     Where a talker heard through a crew vehicle's hull is heard from, on this client's map, if they are heard that
    ///         way now. For tests and diagnostics.
    /// </summary>
    public bool TryGetHullPosition(NetEntity speakerNetEntity, out Vector2 position)
    {
        position = default;
        if (!_hullSpeakers.TryGetValue(speakerNetEntity, out var hullSpeaker) || hullSpeaker.HullPosition is not { } hullPosition)
            return false;

        position = hullPosition;
        return true;
    }

    /// <summary>
    ///     Whether a talker heard through a crew vehicle's hull is in earshot, as of the last frame. For tests and
    ///         diagnostics.
    /// </summary>
    public bool IsHullSpeakerAudible(NetEntity speakerNetEntity)
        => _hullSpeakers.TryGetValue(speakerNetEntity, out var hullSpeaker) && hullSpeaker.Audible;

    /// <summary>
    ///     How far a talker heard through a crew vehicle's hull is heard from there: what their sources are capped at.
    ///         For tests and diagnostics.
    /// </summary>
    public bool TryGetHullRange(NetEntity speakerNetEntity, out float range)
    {
        range = default;
        if (!_hullSpeakers.TryGetValue(speakerNetEntity, out var hullSpeaker) || hullSpeaker.HullPosition == null)
            return false;

        range = MaxDistanceOf(hullSpeaker);
        return true;
    }

    /// <summary>
    ///     Whether audio for this talker is waiting for their entity to reach this client. For tests and diagnostics.
    /// </summary>
    public bool IsWaitingForEntity(NetEntity speakerNetEntity)
        => _pendingSpeakers.ContainsKey(speakerNetEntity);

    /// <summary>
    ///     The playback state for a talker, created if they have none: on their entity when this client knows it, in
    ///         <see cref="_pendingSpeakers"/> until it does.
    /// </summary>
    private KsVoiceSpeaker ResolveSpeaker(NetEntity speakerNetEntity)
    {
        if (TryGetEntity(speakerNetEntity, out var speakerUid) && !TerminatingOrDeleted(speakerUid.Value))
        {
            var playbackComponent = EnsureComp<KsVoicePlaybackComponent>(speakerUid.Value);
            return playbackComponent.Speaker ??= new KsVoiceSpeaker();
        }

        if (!_pendingSpeakers.TryGetValue(speakerNetEntity, out var pendingSpeaker))
            _pendingSpeakers[speakerNetEntity] = pendingSpeaker = new KsVoiceSpeaker();

        return pendingSpeaker;
    }

    private KsVoiceSpeaker ResolveHullSpeaker(NetEntity speakerNetEntity, Vector2 heardPosition, float hullRange, MapId? hullMapId)
    {
        if (!_hullSpeakers.TryGetValue(speakerNetEntity, out var hullSpeaker))
            _hullSpeakers[speakerNetEntity] = hullSpeaker = new KsVoiceSpeaker();

        hullSpeaker.HullPosition = heardPosition;
        hullSpeaker.HullRange = hullRange;
        hullSpeaker.HullMapId = hullMapId;
        return hullSpeaker;
    }

    private void UpdateHullSpeakers(TimeSpan now, MapCoordinates listenerCoordinates)
    {
        _scratchHullDone.Clear();
        foreach (var (speakerNetEntity, speaker) in _hullSpeakers)
        {
            // Their entity, when this client has it: the mask they wear, and whether they are muted here.
            TryGetEntity(speakerNetEntity, out var knownUid);
            var speakerUid = knownUid is { } uid && !TerminatingOrDeleted(uid) ? uid : EntityUid.Invalid;

            speaker.DisposeFinished();
            Schedule(speakerUid, speaker, now);
            UpdateSources(speaker,
                speakerUid,
                speakerUid.IsValid() && IsLocallyMuted(speakerUid),
                listenerCoordinates,
                now,
                hullPosition: speaker.HullPosition);

            if (now - speaker.LastReceived > SpeakerTimeout && !speaker.HasSources)
                _scratchHullDone.Add(speakerNetEntity);
        }

        foreach (var speakerNetEntity in _scratchHullDone)
        {
            _hullSpeakers[speakerNetEntity].Dispose();
            _hullSpeakers.Remove(speakerNetEntity);
        }
    }

    private void UpdatePendingSpeakers(TimeSpan now)
    {
        _scratchPendingDone.Clear();
        foreach (var (speakerNetEntity, pendingSpeaker) in _pendingSpeakers)
        {
            if (TryGetEntity(speakerNetEntity, out var speakerUid) && !TerminatingOrDeleted(speakerUid.Value))
            {
                // The entity has arrived: its audio moves onto it. If audio sent after the entity arrived already
                //      started a speaker there, that one is newer and wins.
                var playbackComponent = EnsureComp<KsVoicePlaybackComponent>(speakerUid.Value);
                if (playbackComponent.Speaker == null)
                    playbackComponent.Speaker = pendingSpeaker;
                else
                    pendingSpeaker.Dispose();

                _scratchPendingDone.Add(speakerNetEntity);
                continue;
            }

            // Hold only the newest jitter buffer's worth, so playback doesn't start late once the entity arrives.
            pendingSpeaker.KeepNewest(_jitterSamples);
            if (now - pendingSpeaker.LastReceived > SpeakerTimeout)
            {
                pendingSpeaker.Dispose();
                _scratchPendingDone.Add(speakerNetEntity);
            }
        }

        foreach (var speakerNetEntity in _scratchPendingDone)
            _pendingSpeakers.Remove(speakerNetEntity);
    }

    [SubscribeLocalEvent]
    private void OnPlaybackShutdown(Entity<KsVoicePlaybackComponent> entity, ref ComponentShutdown args)
    {
        // The talker's entity is going away (deleted, or the round ended): stop anything of theirs still playing.
        entity.Comp.Speaker?.Dispose();
        entity.Comp.Speaker = null;
    }

    private void StopAll()
    {
        foreach (var pendingSpeaker in _pendingSpeakers.Values)
            pendingSpeaker.Dispose();

        _pendingSpeakers.Clear();

        foreach (var hullSpeaker in _hullSpeakers.Values)
            hullSpeaker.Dispose();

        _hullSpeakers.Clear();

        var playbackEnumerator = EntityQueryEnumerator<KsVoicePlaybackComponent>();
        while (playbackEnumerator.MoveNext(out var speakerUid, out var playbackComponent))
        {
            if (playbackComponent.Speaker is not { } speaker)
                continue;

            speaker.Dispose();
            playbackComponent.Speaker = null;
            if (!playbackComponent.LocallyMuted)
                RemCompDeferred(speakerUid, playbackComponent);
        }
    }
}
