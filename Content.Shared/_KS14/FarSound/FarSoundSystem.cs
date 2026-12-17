using System.Numerics;
using Content.Shared.Atmos.EntitySystems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.FarSound;

// did you know pvs entities in range of you are pvs overriden and so is their parents or whatever

public sealed partial class FarSoundSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedAtmosphereSystem _atmosphereSystem = default!;

    public Filter GetFilter(EntityUid sourceUid, float minimumRange, float maximumRange)
        => GetFilter(_transformSystem.GetMapCoordinates(sourceUid), minimumRange, maximumRange);

    public Filter GetFilter(MapCoordinates ourMapCoordinates, float minimumRange, float maximumRange)
    {

        // dreams of prediction
        // if (_netManager.IsClient)
        // {
        //     var localFilter = Filter.Empty();
        //     if (_playerManager.LocalEntity is not { } localUid)
        //         return localFilter;

        //     var localMapCoordinates = _transformSystem.GetMapCoordinates(localUid);
        //     if (localMapCoordinates.MapId != ourMapCoordinates.MapId)
        //         return localFilter;

        //     var distance = (ourMapCoordinates.Position - localMapCoordinates.Position).Length();
        //     if (distance < minimumRange ||
        //         distance > maximumRange)
        //         return localFilter;

        //     localFilter.AddPlayer(_playerManager.LocalSession!);
        //     return localFilter;
        // }

        var sessions = _playerManager.NetworkedSessions;
        var filter = Filter.Empty();
        if (sessions.Length == 0)
            return filter;

        var minimumRangeSquared = minimumRange * minimumRange;
        var maximumRangeSquared = maximumRange * maximumRange;
        var eligible = new ValueList<ICommonSession>();

        foreach (var session in sessions)
        {
            if (session.AttachedEntity is not { } attachedUid ||
                TerminatingOrDeleted(attachedUid))
                continue;

            var otherMapCoordinates = _transformSystem.GetMapCoordinates(attachedUid);
            if (otherMapCoordinates.MapId != ourMapCoordinates.MapId)
                continue;

            var distanceSquared = (ourMapCoordinates.Position - otherMapCoordinates.Position).LengthSquared();
            if (distanceSquared < minimumRangeSquared ||
                distanceSquared > maximumRangeSquared)
                continue;

            eligible.Add(session);
        }

        if (eligible.Count == 0)
            return filter;

        return filter.AddPlayers(eligible);
    }

    public static AudioParams GetParams(float minimumRange, float maximumRange, AudioParams? providedAudioParams = null)
    {
        var audioParams = providedAudioParams ?? AudioParams.Default;
        audioParams.ReferenceDistance = minimumRange;
        audioParams.MaxDistance = maximumRange;

        return audioParams;
    }

    public (Filter Filter, AudioParams Params) GetData(EntityUid sourceUid, float minimumRange, float maximumRange, AudioParams? providedAudioParams = null)
        => (GetFilter(sourceUid, minimumRange, maximumRange), GetParams(minimumRange, maximumRange, providedAudioParams: providedAudioParams));

    public void PlayFarSound(EntityUid sourceUid, FarSoundData data, EntityUid? userUid = null)
    {
        // fuck i give up on predicting this
        // this would otherwise require map-coordinates which is unfeasible unless every source of farsounds is magically always in PVS for everybaldi on the map
        if (_netManager.IsClient)
            return;

        // Nothing carries far in space.
        if (_atmosphereSystem.IsMapSpace(Transform(sourceUid).MapUid))
            return;

        var (filter, audioParams) = GetData(sourceUid, data.Range.X, data.Range.Y, data.Sound.Params);
        // if (userUid is { })
        //     filter.RemovePlayerByAttachedEntity(userUid.Value);

        // Don't record in replay or something
        _audioSystem.PlayEntity(data.Sound, filter, sourceUid, false, audioParams: audioParams);
    }

    /// <summary>
    ///     Plays <paramref name="data"/> as a static sound at <paramref name="source"/>, which stays put when whatever made it moves
    ///     away. <paramref name="rangeOffset"/> is added to both ends of the range, so the data can say how far past a big source
    ///     (a shuttle's hull) the sound is heard. Does nothing on space maps unless <paramref name="allowInSpace"/>.
    /// </summary>
    public void PlayFarSound(MapCoordinates source, FarSoundData data, float rangeOffset = 0f, bool allowInSpace = false)
    {
        if (_netManager.IsClient)
            return;

        if (!allowInSpace && _atmosphereSystem.IsMapSpace(_mapSystem.GetMapOrInvalid(source.MapId)))
            return;

        var minimumRange = data.Range.X + rangeOffset;
        var maximumRange = data.Range.Y + rangeOffset;
        var filter = GetFilter(source, minimumRange, maximumRange);
        if (filter.Count == 0)
            return;

        var audioParams = GetParams(minimumRange, maximumRange, data.Sound.Params);

        _audioSystem.PlayStatic(data.Sound, filter, _transformSystem.ToCoordinates(source), false, audioParams: audioParams);
    }

    public bool TryPlayFarSound(EntityUid? sourceUid, FarSoundData? data, EntityUid? userUid = null)
    {
        if (sourceUid is not { } ||
            data is not { })
            return false;

        PlayFarSound(sourceUid.Value, data, userUid: userUid);
        return true;
    }
}

[DataDefinition]
public sealed partial class FarSoundData : ISerializationHooks
{
    [DataField(required: true)]
    public SoundSpecifier Sound = default!;

    [DataField(required: true)]
    public Vector2 Range;

    void ISerializationHooks.AfterDeserialization()
    {
        if (Range.X > Range.Y)
            throw new InvalidOperationException($"Provided range had higher minimum {Range.X} than maximum {Range.Y}");
    }
}
