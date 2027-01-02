using System.Diagnostics.CodeAnalysis;
using Robust.Client.Audio;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Audio;

/// <summary>
///     Plays sounds this client makes up for itself, which its replay recording must not keep: playback would start them
///         again, with nothing left to stop a looping one.
/// </summary>
/// <remarks>
///     The shared audio methods take a recordReplay argument, which the client ignores. Playing a loaded stream is the
///         one way it records nothing.
/// </remarks>
public sealed partial class KsUnrecordedAudioSystem : EntitySystem
{
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private AudioSystem _audioSystem = default!;

    public (EntityUid Entity, AudioComponent Component)? PlayGlobal(SoundSpecifier sound, AudioParams? audioParams = null)
    {
        return TryLoad(sound, out var specifier, out var stream)
            ? _audioSystem.PlayGlobal(stream, specifier, audioParams ?? sound.Params)
            : null;
    }

    public (EntityUid Entity, AudioComponent Component)? PlayStatic(SoundSpecifier sound, EntityCoordinates coordinates)
    {
        return TryLoad(sound, out var specifier, out var stream)
            ? _audioSystem.PlayStatic(stream, coordinates, specifier, sound.Params)
            : null;
    }

    private bool TryLoad(SoundSpecifier sound,
        [NotNullWhen(true)] out ResolvedSoundSpecifier? specifier,
        [NotNullWhen(true)] out AudioStream? stream)
    {
        specifier = _audioSystem.ResolveSound(sound);
        var path = _audioSystem.GetAudioPath(specifier);
        if (_resourceCache.TryGetResource<AudioResource>(new ResPath(path), out var resource))
        {
            stream = resource.AudioStream;
            return true;
        }

        Log.Error($"Audio file {path} does not exist.");
        stream = null;
        return false;
    }
}
