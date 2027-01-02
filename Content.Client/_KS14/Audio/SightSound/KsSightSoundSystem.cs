using Content.Client._KS14.Audio;
using Content.Shared._KS14.Audio.SightSound;
using Content.Shared.Examine;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Audio.SightSound;

/// <summary>
///     Plays the sounds of the <see cref="KsSightSoundComponent"/> entities the local player can see. Looks every
///         frame, so that a sound starts on the frame its entity comes into view.
/// </summary>
public sealed partial class KsSightSoundSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private ExamineSystemShared _examineSystem = default!;
    [Dependency] private KsUnrecordedAudioSystem _unrecordedAudioSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<AudioComponent> _audioQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    /// <summary>
    ///     What is playing, by sound file or collection.
    /// </summary>
    private readonly Dictionary<string, Playback> _playbacks = new();

    /// <summary>
    ///     Whose sight <see cref="_playbacks"/> came from.
    /// </summary>
    private EntityUid? _viewerUid;

    public override void Shutdown()
    {
        base.Shutdown();

        StopAll();
        _viewerUid = null;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var localUid = _playerManager.LocalEntity;
        if (localUid != _viewerUid)
        {
            StopAll();
            _viewerUid = localUid;
        }

        if (localUid is not { } viewerUid)
            return;

        PlayWhatIsInSight(viewerUid);
        FadeWhatIsNot();
    }

    private void PlayWhatIsInSight(EntityUid viewerUid)
    {
        var query = AllEntityQuery<KsSightSoundComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sightSound, out var transform))
        {
            var key = GetKey(sightSound.Sound);
            if (_playbacks.TryGetValue(key, out var playback) && playback.Seen)
                continue;

            if (sightSound.LifeStage > ComponentLifeStage.Running || !IsInSight(viewerUid, (uid, sightSound, transform)))
                continue;

            if (playback != null && IsPlaying(playback.StreamUid))
            {
                // Back in sight while dying away.
                if (playback.FadeEndsAt != null)
                    _audioSystem.SetVolume(playback.StreamUid, playback.Volume);
            }
            else
            {
                var audioParams = sightSound.Sound.Params.WithLoop(true);
                if (_unrecordedAudioSystem.PlayGlobal(sightSound.Sound, audioParams) is not { } stream)
                    continue;

                playback = new Playback { StreamUid = stream.Entity, Volume = audioParams.Volume };
                _playbacks[key] = playback;
            }

            playback.Seen = true;
            playback.FadeOut = sightSound.FadeOut;
            playback.FadeEndsAt = null;
        }
    }

    private void FadeWhatIsNot()
    {
        var now = _gameTiming.CurTime;
        foreach (var (key, playback) in _playbacks)
        {
            if (playback.Seen)
            {
                playback.Seen = false;
                continue;
            }

            if (IsPlaying(playback.StreamUid))
            {
                playback.FadeEndsAt ??= now + playback.FadeOut;

                var left = playback.FadeEndsAt.Value - now;
                if (left > TimeSpan.Zero)
                {
                    var fraction = (float)(left / playback.FadeOut);
                    _audioSystem.SetGain(playback.StreamUid, SharedAudioSystem.VolumeToGain(playback.Volume) * fraction);
                    continue;
                }
            }

            _audioSystem.Stop(playback.StreamUid);
            _playbacks.Remove(key);
        }
    }

    private bool IsInSight(EntityUid viewerUid, Entity<KsSightSoundComponent, TransformComponent> entity)
    {
        var viewerTransform = Transform(viewerUid);
        if (entity.Comp2.MapID != viewerTransform.MapID || entity.Comp2.MapID == MapId.Nullspace)
            return false;

        if (_spriteQuery.TryComp(entity, out var sprite) && !sprite.Visible)
            return false;

        if (!_containerSystem.IsInSameOrTransparentContainer((viewerUid, viewerTransform), (entity, entity.Comp2), userSeeInsideSelf: true))
            return false;

        // Rejects by distance before it casts the ray.
        return _examineSystem.InRangeUnOccluded(
            _transformSystem.GetMapCoordinates(viewerUid, viewerTransform),
            _transformSystem.GetMapCoordinates(entity, entity.Comp2),
            entity.Comp1.Range,
            predicate: null);
    }

    private bool IsPlaying(EntityUid streamUid)
    {
        return _audioQuery.HasComp(streamUid) && !EntityManager.IsQueuedForDeletion(streamUid);
    }

    private void StopAll()
    {
        foreach (var playback in _playbacks.Values)
        {
            _audioSystem.Stop(playback.StreamUid);
        }

        _playbacks.Clear();
    }

    private static string GetKey(SoundSpecifier sound)
    {
        return sound is SoundPathSpecifier path ? path.Path.ToString() : ((SoundCollectionSpecifier)sound).Collection!;
    }

    private sealed class Playback
    {
        public EntityUid StreamUid;

        /// <summary>
        ///     The volume to play at while in sight.
        /// </summary>
        public float Volume;

        public TimeSpan FadeOut;

        /// <summary>
        ///     Null unless dying away.
        /// </summary>
        public TimeSpan? FadeEndsAt;

        /// <summary>
        ///     Whether it was seen this frame.
        /// </summary>
        public bool Seen;
    }
}
