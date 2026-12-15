using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared._KS14.Random.Helpers;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Audio.ContinuousSound;

/// <summary>
///     Plays continuous sounds: turns each emitter's <see cref="KsContinuousSoundComponent"/> into client-only audio
///         entities, sequencing start, loop and end itself. Works only when the state changes or a handoff or fade
///         falls due; a steady loop costs nothing per frame.
/// </summary>
public sealed partial class KsContinuousSoundSystem : KsSharedContinuousSoundSystem
{
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private EntityQuery<KsContinuousSoundPendingComponent> _pendingQuery = default!;
    [Dependency] private EntityQuery<KsContinuousSoundPlaybackComponent> _playbackQuery = default!;

    private const int StartClip = 0;
    private const int LoopClip = 1;
    private const int EndClip = 2;

    /// <summary>
    ///     Clip lengths by file. Not per-entity state: the same file is the same length everywhere.
    /// </summary>
    private readonly Dictionary<string, TimeSpan> _lengthCache = new();

    private readonly HashSet<ProtoId<KsContinuousSoundPrototype>> _keys = new();
    private readonly List<EntityUid> _settled = new();

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsContinuousSoundComponent> entity, ref ComponentStartup args)
    {
        MarkReconcile(entity);
    }

    [SubscribeLocalEvent]
    private void OnAfterHandleState(Entity<KsContinuousSoundComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        // Not acted on here: a predicted change reads as undone until it is predicted again later this frame.
        MarkReconcile(entity);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsContinuousSoundComponent> entity, ref ComponentShutdown args)
    {
        // No end clip: a deleted emitter just goes quiet. Its audio children go with it.
        if (_playbackQuery.TryComp(entity, out var playback))
        {
            if (!TerminatingOrDeleted(entity))
                StopEverything(playback);

            playback.Sounds.Clear();
            RemCompDeferred<KsContinuousSoundPlaybackComponent>(entity);
        }

        RemCompDeferred<KsContinuousSoundPendingComponent>(entity);
    }

    protected override void OnChanged(Entity<KsContinuousSoundComponent> entity)
    {
        MarkReconcile(entity);
    }

    private void MarkReconcile(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        EnsureComp<KsContinuousSoundPendingComponent>(uid).Reconcile = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = GameTiming.CurTime;
        var query = EntityQueryEnumerator<KsContinuousSoundPendingComponent, KsContinuousSoundComponent>();
        while (query.MoveNext(out var uid, out var pending, out var continuousSound))
        {
            if (!pending.Reconcile && (pending.NextAt is not { } nextAt || now < nextAt))
                continue;

            pending.Reconcile = false;
            pending.NextAt = Reconcile((uid, continuousSound), now);
            if (pending.NextAt == null)
                _settled.Add(uid);
        }

        foreach (var uid in _settled)
        {
            if (_pendingQuery.TryComp(uid, out var pending) && !pending.Reconcile && pending.NextAt == null)
                RemComp(uid, pending);
        }

        _settled.Clear();
    }

    /// <summary>
    ///     Plans and applies every sound on an emitter.
    /// </summary>
    /// <returns>When something is next due, or null if nothing is.</returns>
    private TimeSpan? Reconcile(Entity<KsContinuousSoundComponent> entity, TimeSpan now)
    {
        var playback = EnsureComp<KsContinuousSoundPlaybackComponent>(entity);

        _keys.Clear();
        _keys.UnionWith(entity.Comp.ActiveSince.Keys);
        _keys.UnionWith(entity.Comp.StoppedAt.Keys);
        _keys.UnionWith(playback.Sounds.Keys);

        var netId = KsSharedRandomExtensions.GetNetId(entity.Owner, EntityManager);
        var tolerance = GameTiming.TickPeriod * 2;
        var finished = new ValueList<ProtoId<KsContinuousSoundPrototype>>();
        TimeSpan? nextDue = null;

        foreach (var key in _keys)
        {
            playback.Sounds.TryGetValue(key, out var streams);

            if (!ProtoMan.TryIndex(key, out var prototype))
            {
                if (streams != null)
                    StopStreams(streams);

                finished.Add(key);
                continue;
            }

            TimeSpan? since = entity.Comp.ActiveSince.TryGetValue(key, out var activeSince) ? activeSince : null;
            TimeSpan? stoppedAt = entity.Comp.StoppedAt.TryGetValue(key, out var stopped) ? stopped : null;

            // The start and loop belong to the start being played, or the one about to be; the end to the stop.
            var onEpoch = since ?? streams?.Playback.ServerSince ?? TimeSpan.Zero;
            var start = ResolveClip(prototype.Start, netId, onEpoch, key, StartClip, out var startLength);
            var loop = ResolveClip(prototype.Loop, netId, onEpoch, key, LoopClip, out var loopLength);
            var end = ResolveClip(prototype.End, netId, stoppedAt ?? TimeSpan.Zero, key, EndClip, out var endLength);
            var timings = KsContinuousSoundTimings.FromPrototype(prototype, startLength, loopLength, endLength);

            var record = streams?.Playback ?? default;
            var plan = KsContinuousSoundPlanner.Plan(timings, since, stoppedAt, ref record, now, tolerance);

            if (streams == null)
            {
                if (plan.Actions == KsContinuousSoundActions.None && record.Phase == KsContinuousSoundPhase.None)
                    continue;

                streams = new KsContinuousSoundStreams();
                playback.Sounds[key] = streams;
            }

            streams.Playback = record;
            Apply(entity, prototype, streams, plan, start, loop, end);

            var fading = UpdateFades(streams, timings, prototype, now);
            if (record.Phase == KsContinuousSoundPhase.None && !fading)
            {
                finished.Add(key);
                continue;
            }

            if (fading)
                nextDue = now;
            else if (record.NextAt is { } recordNext && (nextDue == null || recordNext < nextDue))
                nextDue = recordNext;
        }

        foreach (var key in finished)
            playback.Sounds.Remove(key);

        return nextDue;
    }

    private void Apply(EntityUid uid,
        KsContinuousSoundPrototype prototype,
        KsContinuousSoundStreams streams,
        in KsContinuousSoundPlan plan,
        ResolvedSoundSpecifier? start,
        ResolvedSoundSpecifier? loop,
        ResolvedSoundSpecifier? end)
    {
        if (plan.Has(KsContinuousSoundActions.StopStart))
        {
            streams.StartStream = _audioSystem.Stop(streams.StartStream);
            CancelFade(streams, StartClip);
        }

        if (plan.Has(KsContinuousSoundActions.StopLoop))
        {
            streams.LoopStream = _audioSystem.Stop(streams.LoopStream);
            CancelFade(streams, LoopClip);
        }

        if (plan.Has(KsContinuousSoundActions.StopEnd))
        {
            streams.EndStream = _audioSystem.Stop(streams.EndStream);
            CancelFade(streams, EndClip);
        }

        if (plan.Has(KsContinuousSoundActions.FadeStart))
            BeginFade(StartClip, ref streams.StartStream, streams, plan.FadeOutFrom, MergeParams(prototype.Params, prototype.Start?.Params));

        if (plan.Has(KsContinuousSoundActions.FadeLoop))
            BeginFade(LoopClip, ref streams.LoopStream, streams, plan.FadeOutFrom, MergeParams(prototype.Params, prototype.Loop?.Params));

        // A play replaces whatever of that clip is still playing, fading copy included. A refused one (the concurrency
        //      cap, a missing file) leaves nothing to stop and isn't retried.
        if (plan.Has(KsContinuousSoundActions.PlayStart))
        {
            streams.StartStream = _audioSystem.Stop(streams.StartStream);
            CancelFade(streams, StartClip);
            streams.StartStream = Play(uid, start, MergeParams(prototype.Params, prototype.Start?.Params), plan.StartOffset, looped: false);
        }

        if (plan.Has(KsContinuousSoundActions.PlayLoop))
        {
            streams.LoopStream = _audioSystem.Stop(streams.LoopStream);
            CancelFade(streams, LoopClip);
            streams.LoopStream = Play(uid, loop, MergeParams(prototype.Params, prototype.Loop?.Params), plan.LoopOffset, looped: true);
        }

        if (plan.Has(KsContinuousSoundActions.PlayEnd))
        {
            streams.EndStream = _audioSystem.Stop(streams.EndStream);
            CancelFade(streams, EndClip);
            streams.EndStream = Play(uid, end, MergeParams(prototype.Params, prototype.End?.Params), plan.EndOffset, looped: false);
        }
    }

    private EntityUid? Play(EntityUid uid, ResolvedSoundSpecifier? sound, AudioParams audioParams, TimeSpan offset, bool looped)
    {
        if (sound == null)
            return null;

        audioParams = audioParams.WithLoop(looped).WithPlayOffset((float)offset.TotalSeconds);
        return _audioSystem.PlayEntity(sound, Filter.Local(), uid, recordReplay: false, audioParams)?.Entity;
    }

    private void BeginFade(int clip,
        ref EntityUid? stream,
        KsContinuousSoundStreams streams,
        TimeSpan from,
        AudioParams audioParams)
    {
        CancelFade(streams, clip);

        if (stream is { } fadingStream)
            streams.Fading[clip] = new KsContinuousSoundFade(fadingStream, from, audioParams.Volume);

        stream = null;
    }

    private void CancelFade(KsContinuousSoundStreams streams, int clip)
    {
        if (streams.Fading[clip] is not { } fade)
            return;

        _audioSystem.Stop(fade.Stream);
        streams.Fading[clip] = null;
    }

    /// <summary>
    ///     Drives the gain of clips fading in or out.
    /// </summary>
    /// <returns>Whether anything is still fading, and so due again next frame.</returns>
    private bool UpdateFades(KsContinuousSoundStreams streams,
        in KsContinuousSoundTimings timings,
        KsContinuousSoundPrototype prototype,
        TimeSpan now)
    {
        var anyFading = false;
        for (var i = 0; i < streams.Fading.Length; i++)
        {
            if (streams.Fading[i] is not { } fade)
                continue;

            var gain = KsContinuousSoundPlanner.FadeOutGain(timings.FadeOut, fade.From, now);
            if (gain <= 0f)
            {
                _audioSystem.Stop(fade.Stream);
                streams.Fading[i] = null;
                continue;
            }

            anyFading = true;
            _audioSystem.SetVolume(fade.Stream, fade.BaseVolume + SharedAudioSystem.GainToVolume(gain));
        }

        var fadingIn = KsContinuousSoundPlanner.IsLoopFadingIn(timings, streams.Playback, now);
        if (streams.LoopStream is { } loopStream
            && (fadingIn || timings.Start == null && timings.FadeIn > TimeSpan.Zero))
        {
            var baseVolume = MergeParams(prototype.Params, prototype.Loop?.Params).Volume;
            var gain = KsContinuousSoundPlanner.LoopFadeInGain(timings, streams.Playback, now);
            _audioSystem.SetVolume(loopStream, gain >= 1f ? baseVolume : baseVolume + SharedAudioSystem.GainToVolume(gain));
        }

        return fadingIn || anyFading;
    }

    private void StopStreams(KsContinuousSoundStreams streams)
    {
        streams.StartStream = _audioSystem.Stop(streams.StartStream);
        streams.LoopStream = _audioSystem.Stop(streams.LoopStream);
        streams.EndStream = _audioSystem.Stop(streams.EndStream);

        for (var i = 0; i < streams.Fading.Length; i++)
        {
            if (streams.Fading[i] is { } fade)
                _audioSystem.Stop(fade.Stream);

            streams.Fading[i] = null;
        }
    }

    private void StopEverything(KsContinuousSoundPlaybackComponent playback)
    {
        foreach (var streams in playback.Sounds.Values)
            StopStreams(streams);
    }

    /// <summary>
    ///     Picks the file a clip plays, the same on every client, and its length.
    /// </summary>
    private ResolvedSoundSpecifier? ResolveClip(SoundSpecifier? sound,
        int netId,
        TimeSpan epoch,
        ProtoId<KsContinuousSoundPrototype> key,
        int clip,
        out TimeSpan? length)
    {
        length = null;
        ResolvedSoundSpecifier? resolved;
        switch (sound)
        {
            case SoundPathSpecifier path:
                resolved = new ResolvedPathSpecifier(path.Path);
                break;
            case SoundCollectionSpecifier { Collection: { } collectionId }:
                var collection = ProtoMan.Index<SoundCollectionPrototype>(collectionId);
                if (collection.PickFiles.Count == 0)
                    return null;

                var index = KsContinuousSoundPlanner.PickIndex(collection.PickFiles.Count, netId, epoch, key.Id, clip);
                resolved = new ResolvedCollectionSpecifier(collectionId, index);
                break;
            default:
                return null;
        }

        var filePath = _audioSystem.GetAudioPath(resolved);
        if (string.IsNullOrEmpty(filePath))
            return null;

        if (!_lengthCache.TryGetValue(filePath, out var cached))
        {
            cached = _audioSystem.GetAudioLength(resolved);
            _lengthCache[filePath] = cached;
        }

        if (cached <= TimeSpan.Zero)
            return null;

        length = cached;
        return resolved;
    }

    /// <summary>
    ///     A clip's params under the sound's shared ones: volumes add, and whatever the clip leaves at its default
    ///         comes from the shared params.
    /// </summary>
    private static AudioParams MergeParams(AudioParams shared, AudioParams? clip)
    {
        var merged = shared;
        merged.Loop = false;
        merged.PlayOffsetSeconds = 0f;

        if (clip is not { } clipParams)
            return merged;

        var defaults = AudioParams.Default;
        merged.Volume = shared.Volume + clipParams.Volume;

        if (!clipParams.Pitch.Equals(defaults.Pitch))
            merged.Pitch = clipParams.Pitch;

        if (!clipParams.MaxDistance.Equals(defaults.MaxDistance))
            merged.MaxDistance = clipParams.MaxDistance;

        if (!clipParams.RolloffFactor.Equals(defaults.RolloffFactor))
            merged.RolloffFactor = clipParams.RolloffFactor;

        if (!clipParams.ReferenceDistance.Equals(defaults.ReferenceDistance))
            merged.ReferenceDistance = clipParams.ReferenceDistance;

        merged.Variation = clipParams.Variation ?? shared.Variation;
        return merged;
    }
}
